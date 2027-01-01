using commonItems;
using commonItems.Collections;
using commonItems.Localization;
using ImperatorToCK3.CK3.Armies;
using ImperatorToCK3.CK3.Cultures;
using ImperatorToCK3.CK3.Dynasties;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.CommonUtils;
using ImperatorToCK3.CommonUtils.Map;
using ImperatorToCK3.Imperator.Armies;
using ImperatorToCK3.Imperator.Characters;
using ImperatorToCK3.Imperator.Countries;
using ImperatorToCK3.Mappers.Culture;
using ImperatorToCK3.Mappers.DeathReason;
using ImperatorToCK3.Mappers.Nickname;
using ImperatorToCK3.Mappers.Province;
using ImperatorToCK3.Mappers.Religion;
using ImperatorToCK3.Mappers.Trait;
using ImperatorToCK3.Mappers.UnitType;
using Open.Collections;
using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ImperatorToCK3.CK3.Characters;

internal sealed partial class CharacterCollection : ConcurrentIdObjectCollection<string, Character> {
	internal void ImportImperatorCharacters(
		Imperator.World impWorld,
		ReligionMapper religionMapper,
		CultureMapper cultureMapper,
		CultureCollection ck3Cultures,
		TraitMapper traitMapper,
		NicknameMapper nicknameMapper,
		ProvinceMapper provinceMapper,
		DeathReasonMapper deathReasonMapper,
		DNAFactory dnaFactory,
		CK3LocDB ck3LocDB,
		Date conversionDate,
		Configuration config
	) {
		Logger.Info("Importing Imperator Characters...");

		var unlocalizedImperatorNames = new ConcurrentHashSet<string>();
		
		var nameOverrides = GetImperatorCharacterNameOverrides();

		var parallelOptions = new ParallelOptions {
			MaxDegreeOfParallelism = Environment.ProcessorCount - 1,
		};

		Parallel.ForEach(impWorld.Characters, parallelOptions, irCharacter => {
			ImportImperatorCharacter(
				irCharacter,
				religionMapper,
				cultureMapper,
				traitMapper,
				nicknameMapper,
				impWorld.LocDB,
				ck3LocDB,
				impWorld.MapData,
				provinceMapper,
				deathReasonMapper,
				conversionDate,
				config,
				nameOverrides,
				unlocalizedImperatorNames
			);
		});
	
		if (unlocalizedImperatorNames.Any()) {
			Logger.Warn("Found unlocalized Imperator names: " + string.Join(", ", unlocalizedImperatorNames));
		}
		Logger.Info($"Imported {impWorld.Characters.Count} characters.");

		LinkMothersAndFathers();
		LinkSpouses(conversionDate);
		LinkPrisoners(conversionDate);

		ImportFriendships(impWorld.Characters, conversionDate);
		ImportRivalries(impWorld.Characters, conversionDate);
		Logger.IncrementProgress();

		ImportPregnancies(impWorld.Characters, conversionDate);

		if (config.FallenEagleEnabled) {
			SetCharacterCastes(ck3Cultures, config.CK3BookmarkDate);
		}
	}

	private static FrozenDictionary<string, string> GetImperatorCharacterNameOverrides() {
		const string configurablePath = "configurables/character_name_overrides.txt";
		if (!File.Exists(configurablePath)) {
			Logger.Warn($"{configurablePath} not found, will not override any Imperator character names.");
			return FrozenDictionary<string, string>.Empty;
		}
		var reader = new BufferedReader(File.ReadAllText(configurablePath));
		return reader.GetAssignments().ToFrozenDictionary();
	}

	private void ImportImperatorCharacter(
		Imperator.Characters.Character irCharacter,
		ReligionMapper religionMapper,
		CultureMapper cultureMapper,
		TraitMapper traitMapper,
		NicknameMapper nicknameMapper,
		LocDB irLocDB,
		CK3LocDB ck3LocDB,
		MapData irMapData,
		ProvinceMapper provinceMapper,
		DeathReasonMapper deathReasonMapper,
		Date endDate,
		Configuration config,
		FrozenDictionary<string, string> nameOverrides,
		ConcurrentHashSet<string> unlocalizedImperatorNames) {
		// Create a new CK3 character.
		var newCharacter = new Character(
			irCharacter,
			this,
			religionMapper,
			cultureMapper,
			traitMapper,
			nicknameMapper,
			irLocDB,
			ck3LocDB,
			irMapData,
			provinceMapper,
			deathReasonMapper,
			endDate,
			config,
			nameOverrides,
			unlocalizedImperatorNames
		);
		irCharacter.CK3Character = newCharacter;
		AddOrReplace(newCharacter);
	}

	public override void Remove(string key) {
		BulkRemove([key]);
	}

	private void BulkRemove(List<string> keys) {
		foreach (var key in keys) {
			var characterToRemove = this[key];

			characterToRemove.RemoveAllSpouses();
			characterToRemove.RemoveAllConcubines();
			characterToRemove.RemoveAllChildren();

			var irCharacter = characterToRemove.ImperatorCharacter;
			if (irCharacter is not null) {
				irCharacter.CK3Character = null;
			}

			base.Remove(key);
		}

		RemoveCharacterReferencesFromHistory(keys);
	}

	private void RemoveCharacterReferencesFromHistory(List<string> idsToRemove) {
		var idsCapturingGroup = "(" + string.Join('|', idsToRemove) + ")";

		// Effects like "break_alliance = character:ID" entries should be removed.
		const string commandsGroup = "(break_alliance|make_concubine)";
		var simpleCommandsRegex = new Regex(commandsGroup + @"\s*=\s*character:" + idsCapturingGroup + @"\s*\b");

		foreach (var character in this) {
			var effectsHistoryField = character.History.Fields["effects"];
			if (effectsHistoryField is not LiteralHistoryField effectsLiteralField) {
				Logger.Warn($"Effects history field for character {character.Id} is not a literal field!");
				continue;
			}
			if (effectsLiteralField.EntriesCount == 0) {
				continue;
			}

			effectsLiteralField.RegexReplaceAllEntries(simpleCommandsRegex, string.Empty);

			// Remove all empty effect blocks (effect = { }).
			effectsHistoryField.RemoveAllEntries(entryValue => {
				if (entryValue is not string valueString) {
					return false;
				}

				string trimmedBlock = valueString.Trim();
				if (!trimmedBlock.StartsWith('{') || !trimmedBlock.EndsWith('}')) {
					return false;
				}

				return trimmedBlock[1..^1].Trim().Length == 0;
			});
		}
	}

	private void LinkMothersAndFathers() {
		var motherCounter = 0;
		var fatherCounter = 0;
		foreach (var ck3Character in this) {
			// make links between Imperator characters
			if (ck3Character.ImperatorCharacter is null) {
				// imperatorRegnal characters do not have ImperatorCharacter
				continue;
			}
			var irMotherCharacter = ck3Character.ImperatorCharacter.Mother;
			if (irMotherCharacter is not null) {
				var ck3MotherCharacter = irMotherCharacter.CK3Character;
				if (ck3MotherCharacter is not null) {
					ck3Character.Mother = ck3MotherCharacter;
					++motherCounter;
				} else {
					Logger.Warn($"Imperator mother {irMotherCharacter.Id} has no CK3 character!");
				}
			}

			// make links between Imperator characters
			var irFatherCharacter = ck3Character.ImperatorCharacter.Father;
			if (irFatherCharacter is not null) {
				var ck3FatherCharacter = irFatherCharacter.CK3Character;
				if (ck3FatherCharacter is not null) {
					ck3Character.Father = ck3FatherCharacter;
					++fatherCounter;
				} else {
					Logger.Warn($"Imperator father {irFatherCharacter.Id} has no CK3 character!");
				}
			}
		}
		Logger.Info($"{motherCounter} mothers and {fatherCounter} fathers linked in CK3.");
	}

	private void LinkSpouses(Date conversionDate) {
		var spouseCounter = 0;
		foreach (var ck3Character in this) {
			if (ck3Character.Female) {
				continue; // we set spouses for males to avoid doubling marriages
			}
			// make links between Imperator characters
			if (ck3Character.ImperatorCharacter is null) {
				// imperatorRegnal characters do not have ImperatorCharacter
				continue;
			}
			foreach (var impSpouseCharacter in ck3Character.ImperatorCharacter.Spouses.Values) {
				var ck3SpouseCharacter = impSpouseCharacter.CK3Character;
				if (ck3SpouseCharacter is null) {
					Logger.Warn($"Imperator spouse {impSpouseCharacter.Id} has no CK3 character!");
					continue;
				}

				// Imperator saves don't seem to store marriage date
				Date estimatedMarriageDate = GetEstimatedMarriageDate(ck3Character.ImperatorCharacter, impSpouseCharacter, conversionDate);

				ck3Character.AddSpouse(estimatedMarriageDate, ck3SpouseCharacter);
				++spouseCounter;
			}
		}
		Logger.Info($"{spouseCounter} spouses linked in CK3.");
	}

	private static Date GetEstimatedMarriageDate(Imperator.Characters.Character imperatorCharacter, Imperator.Characters.Character imperatorSpouse, Date conversionDate) {
		// Imperator saves don't seem to store marriage date.

		var marriageDeathDate = GetMarriageDeathDate(imperatorCharacter, imperatorSpouse);
		var birthDateOfCommonChild = GetBirthDateOfFirstCommonChild(imperatorCharacter, imperatorSpouse);
		if (birthDateOfCommonChild is not null) {
			// We assume the child was conceived after marriage.
			var estimatedConceptionDate = birthDateOfCommonChild.Value.ChangeByDays(-280);
			if (marriageDeathDate is not null && marriageDeathDate < estimatedConceptionDate) {
				estimatedConceptionDate = marriageDeathDate.Value.ChangeByDays(-1);
			}
			return estimatedConceptionDate;
		}

		if (marriageDeathDate is not null) {
			return marriageDeathDate.Value.ChangeByDays(-1); // Death is not a good moment to marry.
		}

		return conversionDate;
	}

	private static Date? GetBirthDateOfFirstCommonChild(Imperator.Characters.Character father, Imperator.Characters.Character mother) {
		Date? firstChildBirthDate = null;

		if (father.Children.Count > 0 && mother.Children.Count > 0) {
			var smallerCollection = father.Children.Count <= mother.Children.Count ? father.Children : mother.Children;
			var largerCollection = father.Children.Count > mother.Children.Count ? father.Children : mother.Children;

			foreach (var (childId, child) in smallerCollection) {
				if (!largerCollection.ContainsKey(childId)) {
					continue;
				}
				if (firstChildBirthDate is null || child.BirthDate < firstChildBirthDate) {
					firstChildBirthDate = child.BirthDate;
				}
			}
			if (firstChildBirthDate is not null) {
				return firstChildBirthDate;
			}
		}

		foreach (var unborn in mother.Unborns) {
			if (unborn.FatherId != father.Id) {
				continue;
			}
			if (firstChildBirthDate is null || unborn.BirthDate < firstChildBirthDate) {
				firstChildBirthDate = unborn.BirthDate;
			}
		}

		return firstChildBirthDate;
	}

	private static Date? GetMarriageDeathDate(Imperator.Characters.Character husband, Imperator.Characters.Character wife) {
		if (husband.DeathDate is not null && wife.DeathDate is not null) {
			return husband.DeathDate < wife.DeathDate ? husband.DeathDate : wife.DeathDate;
		}
		return husband.DeathDate ?? wife.DeathDate;
	}

	private void LinkPrisoners(Date date) {
		var prisonerCount = this.Count(character => character.LinkJailor(date));
		Logger.Info($"{prisonerCount} prisoners linked with jailors in CK3.");
	}

	private static void ImportFriendships(Imperator.Characters.CharacterCollection irCharacters, Date conversionDate) {
		Logger.Info("Importing friendships...");
		foreach (var irCharacter in irCharacters) {
			var ck3Character = irCharacter.CK3Character;
			if (ck3Character is null) {
				Logger.Warn($"Imperator character {irCharacter.Id} has no CK3 character!");
				continue;
			}

			foreach (var irFriendId in irCharacter.FriendIds) {
				// Make sure to only add this relation once.
				if (irCharacter.Id.CompareTo(irFriendId) > 0) {
					continue;
				}

				var irFriend = irCharacters[irFriendId];
				var ck3Friend = irFriend.CK3Character;

				if (ck3Friend is not null) {
					var effectStr = $"{{ set_relation_friend={{ reason=friend_generic_history target=character:{ck3Friend.Id} }} }}";
					ck3Character.History.AddFieldValue(conversionDate, "effects", "effect", effectStr);
				} else {
					Logger.Warn($"Imperator friend {irFriendId} has no CK3 character!");
				}
			}
		}
	}

	private static void ImportRivalries(Imperator.Characters.CharacterCollection irCharacters, Date conversionDate) {
		Logger.Info("Importing rivalries...");
		foreach (var irCharacter in irCharacters) {
			var ck3Character = irCharacter.CK3Character;
			if (ck3Character is null) {
				Logger.Warn($"Imperator character {irCharacter.Id} has no CK3 character!");
				continue;
			}

			foreach (var irRivalId in irCharacter.RivalIds) {
				// Make sure to only add this relation once.
				if (irCharacter.Id.CompareTo(irRivalId) > 0) {
					continue;
				}

				var irRival = irCharacters[irRivalId];
				var ck3Rival = irRival.CK3Character;

				if (ck3Rival is not null) {
					var effectStr = $"{{ set_relation_rival={{ reason=rival_historical target=character:{ck3Rival.Id} }} }}";
					ck3Character.History.AddFieldValue(conversionDate, "effects", "effect", effectStr);
				} else {
					Logger.Warn($"Imperator rival {irRivalId} has no CK3 character!");
				}
			}
		}
	}
	private void ImportPregnancies(Imperator.Characters.CharacterCollection imperatorCharacters, Date conversionDate) {
		Logger.Info("Importing pregnancies...");
		foreach (var character in this) {
			if (!character.Female) {
				continue;
			}

			var imperatorFemale = character.ImperatorCharacter;
			if (imperatorFemale is null) {
				continue;
			}

			foreach (var unborn in imperatorFemale.Unborns) {
				var conceptionDate = unborn.EstimatedConceptionDate;

				// in CK3 the make_pregnant effect used in character history is executed on game start, so
				// it only makes sense to convert pregnancies that lasted around 3 months or less
				// (longest recorded pregnancy was around 12 months)
				var pregnancyLength = conversionDate.DiffInYears(conceptionDate);
				if (pregnancyLength > 0.25) {
					continue;
				}

				if (!imperatorCharacters.TryGetValue(unborn.FatherId, out var imperatorFather)) {
					continue;
				}

				var ck3Father = imperatorFather.CK3Character;
				if (ck3Father is null) {
					continue;
				}

				character.Pregnancies.Add(new(ck3Father.Id, character.Id, unborn.BirthDate, unborn.IsBastard));
			}
		}

		Logger.IncrementProgress();
	}

	private void SetCharacterCastes(CultureCollection cultures, Date ck3BookmarkDate) {
		var casteSystemCultureIds = GetCasteSystemCultureIds(cultures);
		var learningEducationTraits = GetLearningEducationTraits();

		foreach (var character in GetCharactersOrderedByBirthDateIfNeeded(this)) {
			if (character.ImperatorCharacter is null) {
				continue;
			}

			var cultureId = character.GetCultureId(ck3BookmarkDate);
			if (cultureId is null || !casteSystemCultureIds.Contains(cultureId)) {
				continue;
			}

			// The caste is hereditary.
			var inheritedCaste = GetInheritedCasteTrait(character);
			if (inheritedCaste is not null) {
				character.AddBaseTrait(inheritedCaste);
				continue;
			}

			// Try to set caste based on character's traits.
			character.AddBaseTrait(HasAnyTrait(character.BaseTraits, learningEducationTraits) ? "brahmin" : "kshatriya");
		}
	}

	private static FrozenSet<string> GetCasteSystemCultureIds(CultureCollection cultures) {
		return cultures
			.Where(c => c.TraditionIds.Contains("tradition_caste_system"))
			.Select(c => c.Id)
			.ToFrozenSet();
	}

	private static HashSet<string> GetLearningEducationTraits() {
		return [
			"education_learning_1", "education_learning_2", "education_learning_3", "education_learning_4"
		];
	}

	private static string? GetInheritedCasteTrait(Character character) {
		var fatherTrait = character.Father is not null ? GetCasteTraitFromParent(character.Father) : null;
		if (fatherTrait is not null) {
			return fatherTrait;
		}

		return character.Mother is not null ? GetCasteTraitFromParent(character.Mother) : null;
	}

	private static string? GetCasteTraitFromParent(Character parentCharacter) {
		foreach (var trait in parentCharacter.BaseTraits) {
			switch (trait) {
				case "brahmin":
				case "kshatriya":
				case "vaishya":
				case "shudra":
					return trait;
			}
		}

		return null;
	}

	private static bool HasAnyTrait(List<string> traits, HashSet<string> relevantTraits) {
		foreach (var trait in traits) {
			if (relevantTraits.Contains(trait)) {
				return true;
			}
		}

		return false;
	}

	private static List<Character> GetCharactersOrderedByBirthDateIfNeeded(CharacterCollection characters) {
		using var enumerator = characters.GetEnumerator();
		if (!enumerator.MoveNext()) {
			return [];
		}

		var orderedCharacters = new List<Character> { enumerator.Current };
		var previousBirthDate = enumerator.Current.BirthDate;
		var needsSorting = false;
		while (enumerator.MoveNext()) {
			var currentCharacter = enumerator.Current;
			if (currentCharacter.BirthDate < previousBirthDate) {
				needsSorting = true;
			}
			orderedCharacters.Add(currentCharacter);
			previousBirthDate = currentCharacter.BirthDate;
		}

		if (needsSorting) {
			orderedCharacters.Sort((left, right) => left.BirthDate.CompareTo(right.BirthDate));
		}

		return orderedCharacters;
	}

	public void LoadCharacterIDsToPreserve(Date ck3BookmarkDate) {
		Logger.Debug("Loading IDs of CK3 characters to preserve...");

		const string configurablePath = "configurables/ck3_characters_to_preserve.txt";
		var parser = new Parser(implicitVariableHandling: false);
		parser.RegisterKeyword("keep_as_is", reader => {
			var ids = reader.GetStrings();
			foreach (var id in ids) {
				if (!TryGetValue(id, out var character)) {
					continue;
				}

				character.IsNonRemovable = true;
			}
		});
		parser.RegisterKeyword("after_bookmark_date", reader => {
			var ids = reader.GetStrings();
			foreach (var id in ids) {
				if (!TryGetValue(id, out var character)) {
					continue;
				}

				character.IsNonRemovable = true;
				character.BirthDate = ck3BookmarkDate.ChangeByDays(1);
				character.DeathDate = ck3BookmarkDate.ChangeByDays(2);
				// Remove all dated history entries other than birth and death.
				foreach (var field in character.History.Fields) {
					if (field.Id == "birth" || field.Id == "death") {
						continue;
					}
					field.DateToEntriesDict.Clear();
				}
			}
		});
		parser.IgnoreAndLogUnregisteredItems();
		parser.ParseFile(configurablePath);
	}

	internal void PurgeUnneededCharacters(Title.LandedTitles titles, DynastyCollection dynasties, HouseCollection houses, Date ck3BookmarkDate) {
		Logger.Info("Purging unneeded characters...");

		// Characters from CK3 that hold titles at the bookmark date should be kept.
		// Characters from I:R should be kept (the unimportant ones have already been purged during I:R processing).
		// Also keep landed, animation test, and script-protected characters.
		var (landedCharacters, charactersToCheck) = ClassifyCharactersForPurge(titles, ck3BookmarkDate);
		// Members of landed dynasties will be preserved, unless dead and childless.
		var dynastyIdsOfLandedCharacters = GetDynastyIdsOfLandedCharacters(landedCharacters, ck3BookmarkDate);

		// Precompute which candidates belong to landed dynasties. Candidates outside landed dynasties
		// are always removed; candidates inside them are removed once no remaining character references
		// them as a parent. Removing a candidate can make its parents childless, so this is a
		// leaf-pruning fixed point. Processing it with a work queue avoids rescanning all characters
		// on every generation of removals.
		var candidatesById = new Dictionary<string, Character>(charactersToCheck.Length, StringComparer.Ordinal);
		var candidateInLandedDynasty = new Dictionary<string, bool>(charactersToCheck.Length, StringComparer.Ordinal);
		foreach (var character in charactersToCheck) {
			candidatesById[character.Id] = character;
			var dynastyId = character.GetDynastyId(ck3BookmarkDate);
			candidateInLandedDynasty[character.Id] = dynastyId is not null && dynastyIdsOfLandedCharacters.Contains(dynastyId);
		}

		var candidateParentIds = new Dictionary<string, (string? MotherId, string? FatherId)>(charactersToCheck.Length, StringComparer.Ordinal);
		var childReferencesById = new Dictionary<string, int>(StringComparer.Ordinal);
		BuildParentReferenceCounts(candidatesById, candidateParentIds, childReferencesById);

		var removedIds = FindCharactersToRemove(
			charactersToCheck,
			candidateInLandedDynasty,
			candidateParentIds,
			childReferencesById
		);
		RemovePurgedCharacters(charactersToCheck, removedIds);

		// At this point we probably have many dynasties with no characters left.
		// Let's purge them.
		PurgeEmptyDynastyContainers(dynasties, houses, ck3BookmarkDate);
	}

	private void BuildParentReferenceCounts(
		Dictionary<string, Character> candidatesById,
		Dictionary<string, (string? MotherId, string? FatherId)> candidateParentIds,
		Dictionary<string, int> childReferencesById
	) {
		// Number of remaining characters referencing each ID as a parent. A character referencing the
		// same parent as both mother and father only counts once, matching the old HashSet cache.
		foreach (var character in this) {
			var motherId = character.MotherId;
			var fatherId = character.FatherId;
			if (candidatesById.ContainsKey(character.Id)) {
				candidateParentIds[character.Id] = (motherId, fatherId);
			}
			if (motherId is not null) {
				IncrementReferenceCount(childReferencesById, motherId);
			}
			if (fatherId is not null && fatherId != motherId) {
				IncrementReferenceCount(childReferencesById, fatherId);
			}
		}

		static void IncrementReferenceCount(Dictionary<string, int> counts, string parentId) {
			counts[parentId] = counts.TryGetValue(parentId, out int count) ? count + 1 : 1;
		}
	}

	private static HashSet<string> FindCharactersToRemove(
		Character[] charactersToCheck,
		Dictionary<string, bool> candidateInLandedDynasty,
		Dictionary<string, (string? MotherId, string? FatherId)> candidateParentIds,
		Dictionary<string, int> childReferencesById
	) {
		var removedIds = new HashSet<string>(StringComparer.Ordinal);
		var queue = new Queue<string>();
		foreach (var character in charactersToCheck) {
			var id = character.Id;
			if (!candidateInLandedDynasty[id]
				|| !childReferencesById.TryGetValue(id, out int referenceCount)
				|| referenceCount == 0) {
				removedIds.Add(id);
				queue.Enqueue(id);
			}
		}

		while (queue.Count > 0) {
			var removedId = queue.Dequeue();
			var (motherId, fatherId) = candidateParentIds[removedId];
			DecrementReferenceCountAndQueueIfChildless(motherId);
			if (fatherId is not null && fatherId != motherId) {
				DecrementReferenceCountAndQueueIfChildless(fatherId);
			}
		}

		return removedIds;

		void DecrementReferenceCountAndQueueIfChildless(string? parentId) {
			if (parentId is null
				|| removedIds.Contains(parentId)
				|| !candidateInLandedDynasty.TryGetValue(parentId, out bool inLandedDynasty)
				|| !inLandedDynasty
				|| !childReferencesById.TryGetValue(parentId, out int count)) {
				return;
			}

			count--;
			childReferencesById[parentId] = count;
			if (count == 0) {
				removedIds.Add(parentId);
				queue.Enqueue(parentId);
			}
		}
	}

	private void RemovePurgedCharacters(Character[] charactersToCheck, HashSet<string> removedIds) {
		if (removedIds.Count == 0) {
			return;
		}

		// Preserve collection order for the removal pass.
		var removedCharacterIds = new List<string>(removedIds.Count);
		foreach (var character in charactersToCheck) {
			if (removedIds.Contains(character.Id)) {
				removedCharacterIds.Add(character.Id);
			}
		}
		BulkRemove(removedCharacterIds);
		Logger.Debug($"Purged {removedCharacterIds.Count} unneeded characters.");
	}

	private (List<Character> landedCharacters, Character[] charactersToCheck) ClassifyCharactersForPurge(Title.LandedTitles titles, Date ck3BookmarkDate) {
		var currentTitleHolderIds = titles.GetHolderIdsForAllTitlesExceptNobleFamilyTitles(ck3BookmarkDate);
		var landedCharacters = new List<Character>();
		var charactersToCheck = new List<Character>();
		foreach (var character in this) {
			if (currentTitleHolderIds.Contains(character.Id)) {
				landedCharacters.Add(character);
				continue;
			}

			if (character.FromImperator || character.Id.StartsWith("animation_test_", StringComparison.Ordinal) || character.IsNonRemovable) {
				continue;
			}

			charactersToCheck.Add(character);
		}

		return (landedCharacters, [.. charactersToCheck]);
	}

	private static HashSet<string> GetDynastyIdsOfLandedCharacters(IEnumerable<Character> landedCharacters, Date ck3BookmarkDate) {
		var dynastyIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var landedCharacter in landedCharacters) {
			var dynastyId = landedCharacter.GetDynastyId(ck3BookmarkDate);
			if (dynastyId is not null) {
				dynastyIds.Add(dynastyId);
			}
		}
		return dynastyIds;
	}

	private void PurgeEmptyDynastyContainers(DynastyCollection dynasties, HouseCollection houses, Date ck3BookmarkDate) {
		houses.PurgeUnneededHouses(this, ck3BookmarkDate);
		dynasties.PurgeUnneededDynasties(this, houses, ck3BookmarkDate);
		dynasties.FlattenDynastiesWithNoFounders(this, houses, ck3BookmarkDate);
	}

	public void RemoveEmployerIdFromLandedCharacters(Title.LandedTitles titles, Date conversionDate) {
		Logger.Info("Removing employer id from landed characters...");
		var landedCharacterIds = titles.GetHolderIdsForAllTitlesExceptNobleFamilyTitles(conversionDate);
		foreach (var character in this) {
			if (!landedCharacterIds.Contains(character.Id)) {
				continue;
			}

			character.History.Fields["employer"].RemoveAllEntries();
		}

		Logger.IncrementProgress();
	}

	/// <summary>
	/// Distributes Imperator countries' gold among rulers and governors
	/// </summary>
	/// <param name="titles">Landed titles collection</param>
	/// <param name="config">Current configuration</param>
	public void DistributeCountriesGold(Title.LandedTitles titles, Configuration config) {
		static void AddGoldToCharacter(Character character, float gold) {
			if (character.Gold is null) {
				character.Gold = gold;
			} else {
				character.Gold += gold;
			}
		}

		Logger.Info("Distributing countries' gold...");

		var bookmarkDate = config.CK3BookmarkDate;
		var ck3CountriesFromImperator = titles.GetCountriesImportedFromImperator();
		var validVassalCharacterIds = new HashSet<string>(StringComparer.Ordinal);
		var invalidVassalCharacterIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var ck3Country in ck3CountriesFromImperator) {
			var rulerId = ck3Country.GetHolderId(bookmarkDate);
			if (rulerId == "0") {
				Logger.Debug($"Can't distribute gold in {ck3Country} because it has no holder.");
				continue;
			}

			var imperatorGold = ck3Country.ImperatorCountry!.Currencies.Gold * config.ImperatorCurrencyRate;

			validVassalCharacterIds.Clear();
			invalidVassalCharacterIds.Clear();
			foreach (var vassalTitle in ck3Country.GetDeFactoVassals(bookmarkDate).Values) {
				if (vassalTitle.Landless) {
					continue;
				}

				var vassalCharacterId = vassalTitle.GetHolderId(bookmarkDate);
				if (validVassalCharacterIds.Contains(vassalCharacterId) || invalidVassalCharacterIds.Contains(vassalCharacterId)) {
					continue;
				}

				if (TryGetValue(vassalCharacterId, out _)) {
					validVassalCharacterIds.Add(vassalCharacterId);
				} else {
					invalidVassalCharacterIds.Add(vassalCharacterId);
					Logger.Warn($"Character {vassalCharacterId} not found!");
				}
			}

			// Ruler should also get a share, he has double weight, so we add 2 to the count.
			var mouthsToFeedCount = validVassalCharacterIds.Count + 2;

			var goldPerVassal = imperatorGold / mouthsToFeedCount;
			foreach (var vassalCharacterId in validVassalCharacterIds) {
				AddGoldToCharacter(this[vassalCharacterId], goldPerVassal);
				imperatorGold -= goldPerVassal;
			}

			var ruler = this[rulerId];
			AddGoldToCharacter(ruler, imperatorGold);
		}

		Logger.IncrementProgress();
	}

	internal void ImportLegions(
		Title.LandedTitles titles,
		UnitCollection imperatorUnits,
		Imperator.Characters.CharacterCollection imperatorCharacters,
		CountryCollection irCountries,
		Date bookmarkDate,
		UnitTypeMapper unitTypeMapper,
		IdObjectCollection<string, MenAtArmsType> menAtArmsTypes,
		ProvinceMapper provinceMapper,
		CK3LocDB ck3LocDB,
		Configuration config
	) {
		Logger.Info("Importing Imperator armies...");

		var ck3CountriesFromImperator = titles.GetCountriesImportedFromImperator();
		var legionsByCountry = GetLegionsByCountry(imperatorUnits);
		foreach (var ck3Country in ck3CountriesFromImperator) {
			var rulerId = ck3Country.GetHolderId(bookmarkDate);
			if (rulerId == "0") {
				Logger.Debug($"Can't add armies to {ck3Country} because it has no holder.");
				continue;
			}

			var imperatorCountry = ck3Country.ImperatorCountry!;
			if (!legionsByCountry.TryGetValue(imperatorCountry.Id, out var countryLegions)) {
				continue;
			}

			var ruler = this[rulerId];

			if (config.LegionConversion == LegionConversion.MenAtArms) {
				ruler.ImportUnitsAsMenAtArms(countryLegions, bookmarkDate, unitTypeMapper, menAtArmsTypes, ck3LocDB);
			} else if (config.LegionConversion == LegionConversion.SpecialTroops) {
				ruler.ImportUnitsAsSpecialTroops(countryLegions, imperatorCharacters, irCountries, bookmarkDate, unitTypeMapper, provinceMapper, ck3LocDB);
			}
		}

		Logger.IncrementProgress();
	}

	internal static Dictionary<ulong, List<Unit>> GetLegionsByCountry(UnitCollection imperatorUnits) {
		var legionsByCountry = new Dictionary<ulong, List<Unit>>();
		foreach (var unit in imperatorUnits) {
			if (!unit.IsArmy || !unit.IsLegion) {
				continue;
			}

			if (!legionsByCountry.TryGetValue(unit.CountryId, out var countryLegions)) {
				countryLegions = [];
				legionsByCountry[unit.CountryId] = countryLegions;
			}
			countryLegions.Add(unit);
		}

		return legionsByCountry;
	}

	internal void GenerateSuccessorsForOldCharacters(Title.LandedTitles titles, CultureCollection cultures, Date irSaveDate, Date ck3BookmarkDate, ulong randomSeed) {
		Logger.Info("Generating successors for old characters...");

		var titleHolderIds = titles.GetHolderIdsForAllTitlesExceptNobleFamilyTitles(ck3BookmarkDate);
		var oldTitleHolders = new List<Character>();
		foreach (var character in this) {
			if (character.BirthDate >= ck3BookmarkDate || character.DeathDate is not null || ck3BookmarkDate.DiffInYears(character.BirthDate) <= 60) {
				continue;
			}

			if (titleHolderIds.Contains(character.Id)) {
				oldTitleHolders.Add(character);
			} else {
				// For characters that don't hold any titles, just set up a death date.
				// Seed per character, so that the resulting dates don't depend on the order in which the
				// characters happen to be enumerated (they are added by parallel conversion stages).
				Random randomForCharacter = new(GetRandomSeedForCharacter(randomSeed, character.Id));
				SetUpDeathDateForCharacterWithoutTitles(character, irSaveDate, randomForCharacter);
			}
		}

		if (oldTitleHolders.Count == 0) {
			return;
		}

		var titlesByHolderId = new Dictionary<string, List<Title>>(StringComparer.Ordinal);
		foreach (var title in titles) {
			var holderId = title.GetHolderId(ck3BookmarkDate);
			if (holderId == "0") {
				continue;
			}

			if (!titlesByHolderId.TryGetValue(holderId, out var heldTitles)) {
				heldTitles = [];
				titlesByHolderId[holderId] = heldTitles;
			}
			heldTitles.Add(title);
		}

		var cultureIdToMaleNames = new Dictionary<string, string[]>(cultures.Count, StringComparer.Ordinal);
		foreach (var culture in cultures) {
			cultureIdToMaleNames[culture.Id] = [.. culture.MaleNames];
		}

		// Freeze the death dates before the parallel phase below. The successor loop reads the death dates
		// of a character's children to decide whether a living child can inherit, and some of those
		// children are old title holders whose death date is written by their own chain in another thread.
		// Reading the live value would make the outcome depend on thread timing, which changed both the
		// chosen successor and the number of generated successors between runs.
		var deathDates = new Dictionary<string, Date?>(Count, StringComparer.Ordinal);
		foreach (var character in this) {
			deathDates[character.Id] = character.DeathDate;
		}

		// For title holders, generate successors and add them to title history.
		// A chain must not run concurrently with a chain it interacts with: when a title holder's living child
		// is also an old title holder, the parent's chain writes that child's death date and adds children to
		// it, while the child's own chain writes the same character. Two chains touching the same characters
		// made the output depend on thread timing (a character's death date, and through it the number of
		// generated successors, differed between runs).
		// Chains that share no characters still run in parallel: connected groups are processed one group per
		// worker, and within a group in a fixed order.
		var oldTitleHolderIds = oldTitleHolders.Select(character => character.Id).ToFrozenSet(StringComparer.Ordinal);
		var chainsByGroup = GroupInteractingTitleHolders(oldTitleHolders, oldTitleHolderIds);
		Parallel.ForEach(chainsByGroup, group => {
			foreach (var oldCharacter in group.OrderBy(character => character.Id, StringComparer.Ordinal)) {
				GenerateSuccessorsForCharacter(oldCharacter, titlesByHolderId, cultureIdToMaleNames, deathDates, irSaveDate, ck3BookmarkDate, randomSeed);
			}
		});
	}

	/// <summary>
	/// Groups the old title holders so that a character and its old title holder parents end up in the same
	/// group. Chains within a group touch the same characters, so they have to be processed in order.
	/// </summary>
	private List<List<Character>> GroupInteractingTitleHolders(List<Character> oldTitleHolders, FrozenSet<string> oldTitleHolderIds) {
		var neighboursById = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (var oldCharacter in oldTitleHolders) {
			neighboursById[oldCharacter.Id] = [];
		}

		foreach (var oldCharacter in oldTitleHolders) {
			foreach (var parentId in new[] { oldCharacter.FatherId, oldCharacter.MotherId }) {
				if (parentId is null || parentId == oldCharacter.Id || !oldTitleHolderIds.Contains(parentId)) {
					continue;
				}

				neighboursById[oldCharacter.Id].Add(parentId);
				neighboursById[parentId].Add(oldCharacter.Id);
			}
		}

		var groups = new List<List<Character>>();
		var charactersById = new Dictionary<string, Character>(StringComparer.Ordinal);
		foreach (var oldCharacter in oldTitleHolders) {
			charactersById[oldCharacter.Id] = oldCharacter;
		}

		var visitedIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var oldCharacter in oldTitleHolders) {
			if (!visitedIds.Add(oldCharacter.Id)) {
				continue;
			}

			var group = new List<Character>();
			var pendingIds = new Queue<string>();
			pendingIds.Enqueue(oldCharacter.Id);
			while (pendingIds.Count > 0) {
				var currentId = pendingIds.Dequeue();
				group.Add(charactersById[currentId]);
				foreach (var neighbourId in neighboursById[currentId]) {
					if (visitedIds.Add(neighbourId)) {
						pendingIds.Enqueue(neighbourId);
					}
				}
			}

			groups.Add(group);
		}

		return groups;
	}

	/// <summary>
	/// Derives a per-character seed from the save's random seed and the character id.
	/// Hashing the id (rather than using string.GetHashCode, which is randomized per process) keeps
	/// the seed stable between runs, and seeding per character keeps the results independent of the
	/// order in which characters are enumerated.
	/// </summary>
	private static int GetRandomSeedForCharacter(ulong randomSeed, string characterId) {
		const uint fnvOffsetBasis = 2166136261;
		const uint fnvPrime = 16777619;
		var hash = fnvOffsetBasis;
		// Hashing and truncating to int are expected to wrap.
		unchecked {
			foreach (var character in characterId) {
				hash = (hash ^ character) * fnvPrime;
			}

			return (int)(randomSeed ^ hash);
		}
	}

	private static void SetUpDeathDateForCharacterWithoutTitles(Character oldCharacter, Date irSaveDate, Random random) {
		// Roll a dice to determine how much longer the character will live.
		var monthsToLive = random.Next(1, 30 * 12); // Can live up to 30 years more.

		// If the character is female and pregnant, make sure she doesn't die before the pregnancy ends.
		if (oldCharacter is {Female: true, ImperatorCharacter: not null}) {
			Pregnancy? lastPregnancy = null;
			foreach (var pregnancy in oldCharacter.Pregnancies) {
				if (lastPregnancy is null || pregnancy.BirthDate > lastPregnancy.BirthDate) {
					lastPregnancy = pregnancy;
				}
			}
			if (lastPregnancy is not null) {
				oldCharacter.DeathDate = lastPregnancy.BirthDate.ChangeByMonths(monthsToLive);
				return;
			}
		}

		oldCharacter.DeathDate = irSaveDate.ChangeByMonths(monthsToLive);
	}

	private void GenerateSuccessorsForCharacter(Character oldCharacter, Dictionary<string, List<Title>> titlesByHolderId,
		Dictionary<string, string[]> cultureIdToMaleNames, Dictionary<string, Date?> deathDates, Date irSaveDate,
		Date ck3BookmarkDate, ulong randomSeed)
	{
		// Get all titles held by the character.
		var heldTitles = titlesByHolderId[oldCharacter.Id];
		string? dynastyId = oldCharacter.GetDynastyId(ck3BookmarkDate);
		string? dynastyHouseId = oldCharacter.GetDynastyHouseId(ck3BookmarkDate);
		string? faithId = oldCharacter.GetFaithId(ck3BookmarkDate);
		string? riteId = oldCharacter.GetRiteId(ck3BookmarkDate);
		string? cultureId = oldCharacter.GetCultureId(ck3BookmarkDate);
		string[] maleNames = DetermineMaleNamesForSuccessorsOfCharacter(oldCharacter, cultureId, cultureIdToMaleNames, ck3BookmarkDate);

		ulong randomSeedForCharacter = randomSeed ^ (oldCharacter.ImperatorCharacter?.Id ?? 0);
		Random random = new((int)randomSeedForCharacter);

		int successorCount = 0;
		Character currentCharacter = oldCharacter;
		Date currentCharacterBirthDate = currentCharacter.BirthDate;
		while (ck3BookmarkDate.DiffInYears(currentCharacterBirthDate) >= 90) {
			// If the character has living male children, the oldest one will be the successor.
			var successor = GetOldestLivingMaleChild(currentCharacter.Children, deathDates);
				
			Date currentCharacterDeathDate;
			Date successorBirthDate;
			if (successor is not null) {
				successorBirthDate = successor.BirthDate;
					
				currentCharacterDeathDate = DetermineCharacterDeathDate(currentCharacterBirthDate, successorBirthDate, irSaveDate, ck3BookmarkDate, random);
			} else {
				// We don't want all the generated successors on the map to have the same birth date.
				int yearsUntilHeir = random.Next(1, 5);

				int successorAge = random.Next(yearsUntilHeir + 16, 30);
				currentCharacterDeathDate = MakeOldCharacterLiveUntilTheirHeirIsAtLeast16YearsOld(currentCharacterBirthDate, successorAge, irSaveDate, random);

				// Generate a new successor.
				successorBirthDate = currentCharacterDeathDate.ChangeByYears(-successorAge);
				successor = GenerateNewSuccessor(oldCharacter, successorCount, maleNames, successorBirthDate, currentCharacter, cultureId, faithId, riteId, dynastyId, dynastyHouseId, random);
			}

			currentCharacter.DeathDate = currentCharacterDeathDate;
			// On the old character death date, the successor should inherit all titles.
			foreach (var heldTitle in heldTitles) {
				heldTitle.SetHolder(successor, currentCharacterDeathDate);
			}

			// Move to the successor and repeat the process.
			currentCharacter = successor;
			currentCharacterBirthDate = successorBirthDate;
			++successorCount;
		}

		// After the loop, currentCharacter should represent the successor at bookmark date.
		// If oldCharacter was a player character and agesex matches, set the currentCharacter DNA to avoid weird looking character on the bookmark screen.
		if (heldTitles.Any(t => t.PlayerCountry) && currentCharacter.GetAgeSex(ck3BookmarkDate) == oldCharacter.GetAgeSex(ck3BookmarkDate)) {
			currentCharacter.DNA = oldCharacter.DNA;
		}

		TransferCharacterGoldToTheirLivingSuccessor(oldCharacter, currentCharacter);
	}

	/// <summary>
	/// Returns the oldest living male child, breaking ties by id.
	/// </summary>
	/// <remarks>
	/// The children are enumerated from a hash set, so their order is not stable. Sorting on the id keeps
	/// the choice identical between runs even when two children share a birth date, and the frozen death
	/// dates keep it independent of the order in which the parent and the child are processed.
	/// </remarks>
	internal static Character? GetOldestLivingMaleChild(IReadOnlyCollection<Character> children, Dictionary<string, Date?> deathDates) {
		Character? oldestLivingMaleChild = null;
		foreach (var child in children) {
			if (child.Female) {
				continue;
			}

			// Prefer the frozen death date: the live one may be written by another thread in this phase.
			Date? deathDate = deathDates.TryGetValue(child.Id, out var frozenDeathDate) ? frozenDeathDate : child.DeathDate;
			if (deathDate is not null) {
				continue;
			}

			if (oldestLivingMaleChild is null
				|| child.BirthDate < oldestLivingMaleChild.BirthDate
				|| (child.BirthDate == oldestLivingMaleChild.BirthDate
					&& string.CompareOrdinal(child.Id, oldestLivingMaleChild.Id) < 0)) {
				oldestLivingMaleChild = child;
			}
		}

		return oldestLivingMaleChild;
	}

	private static Date MakeOldCharacterLiveUntilTheirHeirIsAtLeast16YearsOld(Date currentCharacterBirthDate,
		int successorAge, Date irSaveDate, Random random)
	{
		// Make the old character live until the heir is at least 16 years old.
		int currentCharacterAge = random.Next(30 + successorAge, 80);
		Date currentCharacterDeathDate = currentCharacterBirthDate.ChangeByYears(currentCharacterAge);
		if (currentCharacterDeathDate <= irSaveDate) {
			currentCharacterDeathDate = irSaveDate.ChangeByDays(1);
		}

		return currentCharacterDeathDate;
	}

	private static Date DetermineCharacterDeathDate(Date currentCharacterBirthDate, Date successorBirthDate,
		Date irSaveDate, Date ck3BookmarkDate, Random random)
	{
		Date currentCharacterDeathDate;
		// Roll dice to determine how much longer the character will live.
		// But make sure the successor is at least 16 years old when the old character dies.
		double successorAgeAtBookmarkDate = ck3BookmarkDate.DiffInYears(successorBirthDate);
		double yearsUntilSuccessorBecomesAnAdult = Math.Max(16 - successorAgeAtBookmarkDate, 0);

		int yearsToLive = random.Next((int)Math.Ceiling(yearsUntilSuccessorBecomesAnAdult), 25);
		int currentCharacterAge = random.Next(30 + yearsToLive, 80);
		currentCharacterDeathDate = currentCharacterBirthDate.ChangeByYears(currentCharacterAge);
		// Needs to be after the save date.
		if (currentCharacterDeathDate <= irSaveDate) {
			currentCharacterDeathDate = irSaveDate.ChangeByDays(1);
		}

		return currentCharacterDeathDate;
	}

	private static void TransferCharacterGoldToTheirLivingSuccessor(Character oldCharacter, Character currentCharacter)
	{
		// Transfer gold to the living successor.
		currentCharacter.Gold = oldCharacter.Gold;
		oldCharacter.Gold = null;
	}

	private Character GenerateNewSuccessor(Character oldCharacter, int successorCount, string[] maleNames,
		Date successorBirthDate, Character currentCharacter, string? cultureId, string? faithId, string? riteId,
		string? dynastyId, string? dynastyHouseId, Random random)
	{
		string id = $"irtock3_{oldCharacter.Id}_successor_{successorCount}";
		string firstName = maleNames[random.Next(0, maleNames.Length)];
		Character successor = new(id, firstName, successorBirthDate, this) {FromImperator = true};
		Add(successor);
		if (currentCharacter.Female) {
			successor.Mother = currentCharacter;
		} else {
			successor.Father = currentCharacter;
		}
		if (cultureId is not null) {
			successor.SetCultureId(cultureId, null);
		}
		if (faithId is not null) {
			successor.SetFaithId(faithId, null);
		}
		if (riteId is not null) {
			successor.SetRiteId(riteId, null);
		}
		if (dynastyId is not null) {
			successor.SetDynastyId(dynastyId, null);
		}
		if (dynastyHouseId is not null) {
			successor.SetDynastyHouseId(dynastyHouseId, null);
		}

		return successor;
	}

	private string[] DetermineMaleNamesForSuccessorsOfCharacter(Character oldCharacter, string? cultureId,
		Dictionary<string, string[]> cultureIdToMaleNames, Date ck3BookmarkDate)
	{
		if (cultureId is not null && cultureIdToMaleNames.TryGetValue(cultureId, out var names) && names.Length > 0) {
			return names;
		}

		// Fallback: try to use the culture of oldCharacter's parents or spouse if different.
		var parentAndSpouseCharacters = new List<Character?> { oldCharacter.Father, oldCharacter.Mother, oldCharacter.GetSpouseIds(ck3BookmarkDate).Select(sId => this[sId]).FirstOrDefault() };
		foreach (var parentOrSpouse in parentAndSpouseCharacters) {
			if (parentOrSpouse is null) {
				continue;
			}

			var parentOrSpouseCultureId = parentOrSpouse.GetCultureId(ck3BookmarkDate);
			if (parentOrSpouseCultureId is null || parentOrSpouseCultureId == cultureId) {
				continue;
			}

			if (cultureIdToMaleNames.TryGetValue(parentOrSpouseCultureId, out var parentOrSpouseCultureNames)) {
				return parentOrSpouseCultureNames;
			}
		}

		// Final fallback: use the character's own name, if female, the father's name.
		Logger.Debug($"Failed to find male names for successors of {oldCharacter.Id}.");
		string[] maleNames;
		if (oldCharacter.Female) {
			maleNames = [oldCharacter.Father?.GetName(ck3BookmarkDate) ?? "Alexander"];
		} else {
			maleNames = [oldCharacter.GetName(ck3BookmarkDate) ?? "Alexander"];
		}

		return maleNames;
	}

	internal void ConvertImperatorCharacterDNA(DNAFactory dnaFactory, int? maxDegreeOfParallelism = null) {
		Logger.Info("Converting Imperator character DNA to CK3...");
		var charactersToConvert = new List<(Character Character, Imperator.Characters.Character ImperatorCharacter, PortraitData PortraitData, Dictionary<string, DNAColorGeneValue> ColorDNAValues)>();
		foreach (var character in this) {
			if (character.ImperatorCharacter is null) {
				continue;
			}

			PortraitData? portraitData = character.ImperatorCharacter.PortraitData;
			if (portraitData is null) {
				continue;
			}

			try {
				var colorDNAValues = dnaFactory.PrecomputeColorDNA(portraitData);
				charactersToConvert.Add((character, character.ImperatorCharacter, portraitData, colorDNAValues));
			} catch (Exception e) {
				Logger.Warn($"Failed to generate DNA for character {character.Id}: {e.Message}");
			}
		}

		void Convert((Character Character, Imperator.Characters.Character ImperatorCharacter, PortraitData PortraitData, Dictionary<string, DNAColorGeneValue> ColorDNAValues) item) {
			try {
				item.Character.DNA = dnaFactory.GenerateDNA(item.ImperatorCharacter, item.PortraitData, item.ColorDNAValues);
			} catch (Exception e) {
				Logger.Warn($"Failed to generate DNA for character {item.Character.Id}: {e.Message}");
			}
		}

		int degree = maxDegreeOfParallelism ?? Math.Max(1, Environment.ProcessorCount - 1);
		if (degree <= 1 || charactersToConvert.Count < 2) {
			foreach (var item in charactersToConvert) {
				Convert(item);
			}
			return;
		}

		Parallel.ForEach(
			charactersToConvert,
			new ParallelOptions { MaxDegreeOfParallelism = degree },
			Convert
		);
	}

	public void RemoveUndefinedTraits(TraitMapper traitMapper) {
		Logger.Info("Removing undefined traits from CK3 character history...");

		var definedTraits = traitMapper.ValidCK3TraitIDs.ToFrozenSet();
		
		foreach (var character in this) {
			if (character.FromImperator) {
				continue;
			}
			
			var traitsField = character.History.Fields["traits"];
			int removedCount = traitsField.RemoveAllEntries(value => !definedTraits.Contains(value.ToString()?.RemQuotes() ?? string.Empty));
			if (removedCount > 0) {
				Logger.Debug($"Removed {removedCount} undefined traits from character {character.Id}.");
			}
		}
	}

	public void RemoveInvalidDynastiesFromHistory(DynastyCollection dynasties) {
		Logger.Info("Removing invalid dynasties from CK3 character history...");

		var validDynastyIds = dynasties.Select(d => d.Id).ToFrozenSet();

		foreach (var character in this) {
			if (character.FromImperator) {
				continue;
			}

			if (!character.History.Fields.TryGetValue("dynasty", out var dynastyField)) {
				continue;
			}

			dynastyField.RemoveAllEntries(value => {
				var dynastyId = value.ToString()?.RemQuotes();

				if (string.IsNullOrWhiteSpace(dynastyId)) {
					return true;
				}

				return !validDynastyIds.Contains(dynastyId);
			});
		}
	}

	internal void CalculateChineseDynasticCycleVariables(Title.LandedTitles titles, Date irEndDate, Date ck3BookmarkDate) {
		var celestialGovTitles = titles
			.Where(t => t.ImperatorCountry is not null &&
			            string.Equals(t.ImperatorCountry.Government, "chinese_empire", StringComparison.Ordinal) &&
			            t.GetDeFactoLiege(ck3BookmarkDate) is null);
		foreach (var title in celestialGovTitles) {
			// Get current holder (can be Imperator character or a generated successor).
			var holderId = title.GetHolderId(ck3BookmarkDate);
			if (holderId.Equals("0", StringComparison.Ordinal) || !TryGetValue(holderId, out var holder)) {
				continue;
			}

			// Calculate "years_with_government" value (estimated years the country had chinese_empire government).
			double yearsWithChineseGov = 0;
			Date dateOfFirstChineseGovTerm = irEndDate;
			foreach (var term in Enumerable.Reverse(title.ImperatorCountry!.RulerTerms)) {
				if (string.Equals(term.Government, "chinese_empire", StringComparison.Ordinal)) {
					dateOfFirstChineseGovTerm = term.StartDate;
				} else {
					// Calculate additional years as half of the years between the
					// start of the last non-Chinese gov term and the first Chinese gob term.
					yearsWithChineseGov += dateOfFirstChineseGovTerm.DiffInYears(term.StartDate) / 2;
					break;
				}
			}
			yearsWithChineseGov += ck3BookmarkDate.DiffInYears(dateOfFirstChineseGovTerm);

			// Calculate "imperator_unrest" based on values from the save.
			double unrest;
			if (title.ImperatorCountry.TotalPowerBase > 0) {
				unrest = title.ImperatorCountry.NonLoyalPowerBase / title.ImperatorCountry.TotalPowerBase;
			} else {
				unrest = 0;
			}

			// Add the variables to character's history.
			string effectStr = $$"""
             {
             set_variable = { name = years_with_government value = {{yearsWithChineseGov.ToString("0.#####", CultureInfo.InvariantCulture)}} }
             set_variable = { name = imperator_unrest value = {{unrest.ToString("0.#####", CultureInfo.InvariantCulture)}} }
             }
             """;
			holder.History.AddFieldValue(ck3BookmarkDate, "effects", "effect", new StringOfItem(effectStr));
		}
	}

	/// <summary>
	/// Stores each ruler's Imperator government ID in the irtock3_ir_gov variable for the converter's game start script.
	/// </summary>
	internal void SetImperatorGovernmentVariables(Title.LandedTitles titles, Date ck3BookmarkDate) {
		HashSet<string> handledHolderIds = new(StringComparer.Ordinal);
		foreach (var title in titles) {
			var government = title.ImperatorCountry?.Government;
			if (string.IsNullOrEmpty(government)) {
				continue;
			}

			var holderId = title.GetHolderId(ck3BookmarkDate);
			if (holderId == "0" || handledHolderIds.Contains(holderId) || !TryGetValue(holderId, out var holder)) {
				continue;
			}

			handledHolderIds.Add(holderId);
			holder.History.AddFieldValue(ck3BookmarkDate, "effects", "effect",
				new StringOfItem($"{{ set_variable = {{ name = irtock3_ir_gov value = flag:{government} }} }}"));
		}
	}
}