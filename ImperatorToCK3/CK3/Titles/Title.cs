using commonItems;
using commonItems.Collections;
using commonItems.Colors;
using commonItems.Exceptions;
using commonItems.Linguistics;
using commonItems.Localization;
using commonItems.Serialization;
using commonItems.SourceGenerators;
using ImperatorToCK3.CK3.Characters;
using ImperatorToCK3.CK3.Localization;
using ImperatorToCK3.CK3.Provinces;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CommonUtils;
using ImperatorToCK3.Imperator.Countries;
using ImperatorToCK3.Imperator.Diplomacy;
using ImperatorToCK3.Imperator.Geography;
using ImperatorToCK3.Imperator.Jobs;
using ImperatorToCK3.Mappers.CoA;
using ImperatorToCK3.Mappers.Culture;
using ImperatorToCK3.Mappers.Government;
using ImperatorToCK3.Mappers.Nickname;
using ImperatorToCK3.Mappers.Province;
using ImperatorToCK3.Mappers.Region;
using ImperatorToCK3.Mappers.Religion;
using ImperatorToCK3.Mappers.SuccessionLaw;
using ImperatorToCK3.Mappers.TagTitle;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ImperatorToCK3.CK3.Titles;

[SerializationByProperties]
internal sealed partial class Title : IPDXSerializable, IIdentifiable<string> {
	public override string ToString() {
		return Id;
	}

	private Title(LandedTitles parentCollection, string id) {
		this.parentCollection = parentCollection;
		Id = id;
		SetRank();
		SetTypeFromId();
	}

	private Title(LandedTitles parentCollection,
		Country country,
		Dependency? dependency,
		CountryCollection imperatorCountries,
		LocDB irLocDB,
		CK3LocDB ck3LocDB,
		ProvinceMapper provinceMapper,
		CoaMapper coaMapper,
		TagTitleMapper tagTitleMapper,
		GovernmentMapper governmentMapper,
		SuccessionLawMapper successionLawMapper,
		DefiniteFormMapper definiteFormMapper,
		ReligionMapper religionMapper,
		CultureMapper cultureMapper,
		NicknameMapper nicknameMapper,
		CharacterCollection characters,
		Date conversionDate,
		Configuration config,
		IReadOnlyCollection<string> enabledCK3Dlcs
	) {
		IsCreatedFromImperator = true;
		this.parentCollection = parentCollection;
		Id = DetermineId(country, dependency, imperatorCountries, tagTitleMapper, irLocDB, ck3LocDB);
		SetRank();
		SetTypeFromId();
		InitializeFromTag(
			country,
			dependency,
			imperatorCountries,
			irLocDB,
			ck3LocDB,
			provinceMapper,
			coaMapper,
			governmentMapper,
			successionLawMapper,
			definiteFormMapper,
			religionMapper,
			cultureMapper,
			nicknameMapper,
			characters,
			conversionDate,
			config,
			enabledCK3Dlcs
		);
	}
	/// <summary>
	/// Constructs a Title from an Imperator governorship.
	/// </summary>
	/// <param name="parentCollection">The collection that will contain this title.</param>
	/// <param name="id">ID that will be assigned to this title.</param>
	/// <param name="governorship">Source Imperator governorship.</param>
	/// <param name="country">Imperator country that owns the governorship.</param>
	/// <param name="irProvinces">Collection of all I:R provinces (not just the ones in the governorship).</param>
	/// <param name="imperatorCharacters">Collection of all I:R characters.</param>
	/// <param name="regionHasMultipleGovernorships">Whether the governorship is in a region with multiple governorships.</param>
	/// <param name="irLocDB">I:R localization database.</param>
	/// <param name="ck3LocDB">CK3 localization database.</param>
	/// <param name="provinceMapper">Province mapper to be used.</param>
	/// <param name="definiteFormMapper">Definite form mapper to be used.</param>
	/// <param name="imperatorRegionMapper">I:R region mapper to be used.</param>
	/// <param name="config">Configuration object.</param>
	private Title(LandedTitles parentCollection,
		string id,
		Governorship governorship,
		Country country,
		Imperator.Provinces.ProvinceCollection irProvinces,
		Imperator.Characters.CharacterCollection imperatorCharacters,
		bool regionHasMultipleGovernorships,
		LocDB irLocDB,
		CK3LocDB ck3LocDB,
		ProvinceMapper provinceMapper,
		DefiniteFormMapper definiteFormMapper,
		ImperatorRegionMapper imperatorRegionMapper,
		Configuration config
	) {
		IsCreatedFromImperator = true;
		this.parentCollection = parentCollection;
		Id = id;
		SetRank();
		SetTypeFromId();
		InitializeFromGovernorship(
			governorship,
			country,
			irProvinces,
			imperatorCharacters,
			regionHasMultipleGovernorships,
			irLocDB,
			ck3LocDB,
			provinceMapper,
			definiteFormMapper,
			imperatorRegionMapper,
			config
		);
	}

	private Title(Title? baseTitle, Title overrideTitle, LandedTitles parentCollection) {
		// Merge titles.
		this.parentCollection = parentCollection;

		Id = overrideTitle.Id;
		SetRank();
		SetTypeFromId();

		if (baseTitle is not null) {
			if (baseTitle.Id != overrideTitle.Id) {
				Logger.Warn($"Merging {overrideTitle.Id} into {Id}! This is unsupported.");
			}
			// Copy vital items for a DeJure only title.
			HasDefiniteForm = baseTitle.HasDefiniteForm;
			RulerUsesTitleName = baseTitle.RulerUsesTitleName;

			Color1 = baseTitle.Color1;
			History = baseTitle.History;
			CoA = baseTitle.CoA;

			CapitalCounty = baseTitle.CapitalCounty;

			AIPrimaryPriority = baseTitle.AIPrimaryPriority;
			RulerUsesTitleName = baseTitle.RulerUsesTitleName;
			CanBeNamedAfterDynasty = baseTitle.CanBeNamedAfterDynasty;
			MaleNames = baseTitle.MaleNames;
			CulturalNames = baseTitle.CulturalNames;

			// Bring base vassals into merged title
			foreach (var vassal in baseTitle.DeJureVassals) {
				vassal.DeJureLiege = this;
			}
		}

		// An explicitly declared type wins over the type inferred from the title ID.
		if (overrideTitle.explicitType is not null) {
			SetTypeInternal(overrideTitle.Type, overrideTitle.explicitType);
		} else if (baseTitle?.explicitType is not null) {
			SetTypeInternal(baseTitle.Type, baseTitle.explicitType);
		}
		landlessOverride = overrideTitle.landlessOverride ?? baseTitle?.landlessOverride;
		nobleFamilyOverride = overrideTitle.nobleFamilyOverride ?? baseTitle?.nobleFamilyOverride;

		DeJureLiege = overrideTitle.DeJureLiege;

		// Bring new LandedTitle.txt style specifications into merged Title
		if (overrideTitle.Color1 is not null) {
			Color1 = overrideTitle.Color1;
		}
		if (overrideTitle.CapitalCountyId is not null) {
			CapitalCountyId = overrideTitle.CapitalCountyId;
		}
		if (overrideTitle.AIPrimaryPriority is not null) {
			AIPrimaryPriority = overrideTitle.AIPrimaryPriority;
		}

		// Bring new vassals into merged title
		foreach (var vassal in overrideTitle.DeJureVassals) {
			vassal.DeJureLiege = this;
		}
	}
	internal void InitializeFromTag(
		Country country,
		Dependency? dependency,
		CountryCollection imperatorCountries,
		LocDB irLocDB,
		CK3LocDB ck3LocDB,
		ProvinceMapper provinceMapper,
		CoaMapper coaMapper,
		GovernmentMapper governmentMapper,
		SuccessionLawMapper successionLawMapper,
		DefiniteFormMapper definiteFormMapper,
		ReligionMapper religionMapper,
		CultureMapper cultureMapper,
		NicknameMapper nicknameMapper,
		CharacterCollection characters,
		Date conversionDate,
		Configuration config,
		IReadOnlyCollection<string> enabledCK3Dlcs
	) {
		ImperatorCountry = country;
		ImperatorCountry.CK3Title = this;

		LocBlock? validatedName = GetValidatedName(country, imperatorCountries, irLocDB);

		HasDefiniteForm = definiteFormMapper.IsDefiniteForm(ImperatorCountry.Name);
		RulerUsesTitleName = false;

		PlayerCountry = ImperatorCountry.PlayerCountry;

		ClearHolderSpecificHistory();

		FillHolderAndGovernmentHistory(country, characters, governmentMapper, irLocDB, ck3LocDB, religionMapper, cultureMapper, nicknameMapper, provinceMapper, config, conversionDate, enabledCK3Dlcs);

		SetColorFromImperatorCountry(country);
		DetermineSuccessionLawsFromImperatorCountry(country, successionLawMapper, conversionDate, enabledCK3Dlcs);
		DetermineCoAFromImperator(country, coaMapper, config);

		// Determine other attributes:
		SetCapitalFromImperatorCountry(country, provinceMapper);
		SetNameLocalizationFromImperatorCountry(country, irLocDB, ck3LocDB, validatedName);
		TrySetAdjectiveLoc(irLocDB, imperatorCountries, ck3LocDB);

		// If country is a subject, convert it to a vassal.
		if (dependency is not null) {
			var overLordTitle = imperatorCountries[dependency.OverlordId].CK3Title;
			if (overLordTitle is null) {
				Logger.Warn($"Can't find CK3 title for country {dependency.OverlordId}, overlord of {country.Id}.");
			}
			if (!config.StaticDeJure) {
				DeJureLiege = overLordTitle;
			}
			SetDeFactoLiege(overLordTitle, dependency.StartDate);
		}
	}

	private void SetColorFromImperatorCountry(Country irCountry) {
		var color1Opt = irCountry.Color1;
		if (color1Opt is not null) {
			Color1 = color1Opt;
		}
	}

	private void DetermineCoAFromImperator(Country irCountry, CoaMapper coaMapper, Configuration config) {
		if (IsCreatedFromImperator || !config.UseCK3Flags) {
			CoA = coaMapper.GetCoaForFlagName(irCountry.Flag, warnIfMissing: true);
		}
	}

	private void DetermineSuccessionLawsFromImperatorCountry(Country irCountry, SuccessionLawMapper successionLawMapper, Date conversionDate, IReadOnlyCollection<string> enabledCK3Dlcs) {
		History.AddFieldValue(conversionDate,
			"succession_laws",
			"succession_laws",
			successionLawMapper.GetCK3LawsForImperatorLaws(irCountry.GetLaws(), irCountry.Government, enabledCK3Dlcs)
		);
	}

	private void SetNameLocalizationFromImperatorCountry(Country irCountry, LocDB irLocDB, CK3LocDB ck3LocDB, LocBlock? validatedName) {
		// determine country name localization
		var nameSet = false;
		if (validatedName is not null) {
			var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
			nameLocBlock.CopyFrom(validatedName);
			nameSet = true;
		}
		if (!nameSet) {
			var irTagLoc = irLocDB.GetLocBlockForKey(irCountry.Tag);
			if (irTagLoc is not null) {
				var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
				nameLocBlock.CopyFrom(irTagLoc);
				nameSet = true;
			}
		}
		if (!nameSet) {
			// use unlocalized name if not empty
			var name = irCountry.Name;
			if (!string.IsNullOrEmpty(name)) {
				Logger.Warn($"Using unlocalized Imperator name {name} as name for {Id}!");
				var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
				nameLocBlock[ConverterGlobals.PrimaryLanguage] = name;
				nameSet = true;
			}
		}
		// giving up
		if (!nameSet) {
			Logger.Warn($"{Id} needs help with localization! {irCountry.Name}?");
		}
	}

	private void SetCapitalFromImperatorCountry(Country irCountry, ProvinceMapper provinceMapper) {
		// Set capital to Imperator tag's capital.
		if (irCountry.CapitalProvinceId is not null) {
			var srcCapital = irCountry.CapitalProvinceId.Value;
			foreach (var ck3ProvId in provinceMapper.GetCK3ProvinceNumbers(srcCapital)) {
				var foundCounty = parentCollection.GetCountyForProvince(ck3ProvId);
				if (foundCounty is null) {
					continue;
				}

				// If the title is a de jure duchy, potential capital must be within it.
				if (Rank == TitleRank.duchy && DeJureVassals.Count > 0 && foundCounty.DeJureLiege?.Id != Id) {
					continue;
				}

				CapitalCounty = foundCounty;
				break;
			}
		}
	}

	/// <summary>
	/// Fills title's history with Imperator and pre-Imperator rulers and sets appropriate government.
	/// </summary>
	private void FillHolderAndGovernmentHistory(Country irCountry,
		CharacterCollection characters,
		GovernmentMapper governmentMapper,
		LocDB irLocDB,
		CK3LocDB ck3LocDB,
		ReligionMapper religionMapper,
		CultureMapper cultureMapper,
		NicknameMapper nicknameMapper,
		ProvinceMapper provinceMapper,
		Configuration config,
		Date conversionDate,
		IReadOnlyCollection<string> enabledCK3Dlcs) {
		// ------------------ determine previous and current holders

		foreach (var impRulerTerm in irCountry.RulerTerms) {
			var rulerTerm = new RulerTerm(
				this,
				impRulerTerm,
				characters,
				governmentMapper,
				irLocDB,
				ck3LocDB,
				religionMapper,
				cultureMapper,
				nicknameMapper,
				provinceMapper,
				config,
				enabledCK3Dlcs
			);

			var characterId = rulerTerm.CharacterId;
			if (characterId is null) {
				continue;
			}
			var gov = rulerTerm.Government;

			var termStartDate = new Date(rulerTerm.StartDate);
			var ruler = characters[characterId];
			if (ruler.DeathDate is not null && ruler.DeathDate < termStartDate) {
				Logger.Warn($"{ruler.Id} can not begin his rule over {Id} after his death, skipping!");
				continue;
			}

			History.AddFieldValue(termStartDate, "holder", "holder", characterId);
			if (gov is not null) {
				History.AddFieldValue(termStartDate, "government", "government", gov);
			}
		}

		if (irCountry.Government is not null) {
			var lastCK3TermGov = GetGovernment(conversionDate);
			var ck3CountryGov = governmentMapper.GetCK3GovernmentForImperatorGovernment(irCountry.Government, Rank, irCountry.PrimaryCulture, enabledCK3Dlcs);
			if (lastCK3TermGov != ck3CountryGov && ck3CountryGov is not null) {
				History.AddFieldValue(conversionDate, "government", "government", ck3CountryGov);
			}

			AddStateFaithHistoryEffectIfAdministrative(characters, conversionDate, lastCK3TermGov, ck3CountryGov);
		}

		string effectStr = $$"""
			{
			set_variable = { name = imperator_tag value = flag:{{irCountry.Tag.ToString()}} }
			}
			""";
		History.AddFieldValue(conversionDate, "effects", "effect", new StringOfItem(effectStr));
	}

	private void AddStateFaithHistoryEffectIfAdministrative(CharacterCollection characters, Date conversionDate, string? lastCK3TermGov, string? ck3CountryGov) {
		// If the government is administrative, add a history effect for setting the state faith.
		string? effectiveGov = ck3CountryGov ?? lastCK3TermGov;
		var holderId = GetHolderId(conversionDate);
		if (effectiveGov == "administrative_government" && characters.TryGetValue(holderId, out var holder)) {
			var holderFaithId = holder.GetFaithId(conversionDate);
			if (holderFaithId is not null) {
				History.AddFieldValue(conversionDate, "effects", "effect",
					$$"""
							{
								if = {
									limit = {
										exists = holder
										holder = { has_government = administrative_government }
									}
									set_state_faith = faith:{{holderFaithId}}
								}
							}
						""");
			}
		}
	}

	private static LocBlock? GetValidatedNameForCountryWithSpecificMonarchFamily(
		LocDB irLocDB,
		string fetchLocKey,
		string baseNameKey,
		string fallbackLocKey,
		string defaultEnglishName
	) {
		var fetchLocBlock = irLocDB.GetLocBlockForKey(fetchLocKey);
		if (fetchLocBlock is null) {
			return fetchLocBlock;
		}

		var modifiedLocBlock = new LocBlock(fetchLocKey, fetchLocBlock);
		var baseNameLoc = irLocDB.GetLocBlockForKey(baseNameKey) ?? new LocBlock(baseNameKey, ConverterGlobals.PrimaryLanguage) {
			[ConverterGlobals.PrimaryLanguage] = defaultEnglishName
		};

		modifiedLocBlock.ModifyForEveryLanguage(
			otherBlock: baseNameLoc,
			(loc, modifyingLoc, language) => {
				var locToReturn = loc?.Replace($"${baseNameKey}$", modifyingLoc);
				if (locToReturn?.Contains("[GetCountry(") == true) {
					locToReturn = irLocDB.GetLocBlockForKey(fallbackLocKey)?[language];
				}
				return locToReturn;
			}
		);

		return modifiedLocBlock;
	}

	private static LocBlock? GetValidatedAdjectiveForCountryWithSpecificMonarchFamily(
		LocDB irLocDB,
		string fetchLocKey,
		string baseAdjKey,
		string fallbackLocKey,
		string defaultEnglishAdj
	) {
		var fetchLocBlock = irLocDB.GetLocBlockForKey(fetchLocKey);
		if (fetchLocBlock is null) {
			return fetchLocBlock;
		}

		var modifiedLocBlock = new LocBlock(fetchLocKey, fetchLocBlock);
		var baseAdjLoc = irLocDB.GetLocBlockForKey(baseAdjKey) ?? new LocBlock(baseAdjKey, ConverterGlobals.PrimaryLanguage) {
			[ConverterGlobals.PrimaryLanguage] = defaultEnglishAdj
		};

		modifiedLocBlock.ModifyForEveryLanguage(
			otherBlock: baseAdjLoc,
			(loc, modifyingLoc, language) => {
				var locToReturn = loc?.Replace($"${baseAdjKey}$", modifyingLoc);
				if (locToReturn?.Contains("[GetCountry(") == true) {
					locToReturn = irLocDB.GetLocBlockForKey(fallbackLocKey)?[language];
				}
				return locToReturn;
			}
		);

		return modifiedLocBlock;
	}

	private static LocBlock? GetValidatedName(Country imperatorCountry, CountryCollection imperatorCountries, LocDB irLocDB) {
		return imperatorCountry.Name switch {
			// Hard code for Antigonid Kingdom, Seleucid Empire and Maurya.
			// These countries use customizable localization for name and adjective.
			"PRY_DYN" when imperatorCountry.Monarch?.Family?.Key == "Antigonid" => GetValidatedNameForCountryWithSpecificMonarchFamily(irLocDB, "get_pry_name_fetch", "PRY", "get_pry_name_fallback", "Antigonid Kingdom"),
			"PRY_DYN" => irLocDB.GetLocBlockForKey("get_pry_name_fallback"),
			"SEL_DYN" when imperatorCountry.Monarch?.Family?.Key == "Seleukid" => GetValidatedNameForCountryWithSpecificMonarchFamily(irLocDB, "get_sel_name_fetch", "SEL", "get_sel_name_fallback", "Seleukid Empire"),
			"SEL_DYN" => irLocDB.GetLocBlockForKey("get_sel_name_fallback"),
			"MRY_DYN" when imperatorCountry.Monarch?.Family?.Key == "Maurya" => GetValidatedNameForCountryWithSpecificMonarchFamily(irLocDB, "get_mry_name_fetch", "MRY", "get_mry_name_fallback", "Maurya"),
			"MRY_DYN" => irLocDB.GetLocBlockForKey("get_mry_name_fallback"),
			_ => imperatorCountry.CountryName.GetNameLocBlock(irLocDB, imperatorCountries),
		};
	}

	public static string DetermineId(
		Country irCountry,
		Dependency? dependency,
		CountryCollection imperatorCountries,
		TagTitleMapper tagTitleMapper,
		LocDB irLocDB,
		CK3LocDB ck3LocDB
	) {
		var validatedName = GetValidatedName(irCountry, imperatorCountries, irLocDB);
		var validatedEnglishName = validatedName?[ConverterGlobals.PrimaryLanguage];

		string? titleId;
		
		if (dependency is not null) {
			var overlord = imperatorCountries[dependency.OverlordId];
			titleId = tagTitleMapper.GetTitleForSubject(irCountry, validatedEnglishName ?? string.Empty, overlord, ck3LocDB);
		} else if (validatedEnglishName is not null) {
			titleId = tagTitleMapper.GetTitleForTag(irCountry, validatedEnglishName, maxTitleRank: TitleRank.hegemony, ck3LocDB);
		} else {
			titleId = tagTitleMapper.GetTitleForTag(irCountry, ck3LocDB);
		}

		return titleId ?? throw new ArgumentException($"Country {irCountry.Tag} could not be mapped to CK3 Title!", nameof(irCountry));
	}

	public static string? DetermineId(Governorship governorship, LandedTitles titles, Imperator.Provinces.ProvinceCollection irProvinces, ProvinceCollection ck3Provinces, ImperatorRegionMapper imperatorRegionMapper, TagTitleMapper tagTitleMapper, ProvinceMapper provMapper) {
		var country = governorship.Country;
		if (country.CK3Title is null) {
			Logger.Debug($"{country.Tag} governorship of {governorship.Region.Id} could not be mapped to CK3 title: country has no CK3Title.");
			return null;
		}
		return tagTitleMapper.GetTitleForGovernorship(governorship, titles, irProvinces, ck3Provinces, imperatorRegionMapper, provMapper);
	}

	public void InitializeFromGovernorship(
		Governorship governorship,
		Country country,
		Imperator.Provinces.ProvinceCollection irProvinces,
		Imperator.Characters.CharacterCollection imperatorCharacters,
		bool regionHasMultipleGovernorships,
		LocDB irLocDB,
		CK3LocDB ck3LocDB,
		ProvinceMapper provinceMapper,
		DefiniteFormMapper definiteFormMapper,
		ImperatorRegionMapper imperatorRegionMapper,
		Configuration config
	) {
		var governorshipStartDate = governorship.StartDate;

		if (country.CK3Title is null) {
			throw new ConverterException($"{country.Tag} governorship of {governorship.Region.Id} could not be mapped to CK3 title: liege doesn't exist!");
		}

		ClearHolderSpecificHistory();

		if (!config.StaticDeJure) {
			DeJureLiege = country.CK3Title;
		}
		SetDeFactoLiege(country.CK3Title, governorshipStartDate);

		HasDefiniteForm = definiteFormMapper.IsDefiniteForm(governorship.Region.Id);
		RulerUsesTitleName = false;

		PlayerCountry = false;

		var impGovernor = imperatorCharacters[governorship.CharacterId];

		// ------------------ determine holder
		History.AddFieldValue(governorshipStartDate, "holder", "holder", $"imperator{impGovernor.Id}");

		// Determine government.
		Date normalizedGovernorshipStartDate = governorshipStartDate.Year >= 2 ? governorshipStartDate : new(2, 1, 1);
		string? currentCK3LiegeGov = country.CK3Title.GetGovernment(config.CK3BookmarkDate);
		TrySetGovernmentForTitleFromGovernorship(
			governorship,
			country,
			country.CK3Title.GetGovernment(normalizedGovernorshipStartDate),
			normalizedGovernorshipStartDate,
			currentCK3LiegeGov,
			config.CK3BookmarkDate
		);
		SetColorFromImperatorGovernorship(governorship, country);

		DetermineSuccessionLawsFromImperatorGovernorship(governorshipStartDate, currentCK3LiegeGov);

		// ------------------ determine CoA
		CoA = null; // using game-randomized CoA

		DetermineCapitalFromImperatorGovernorship(governorship, provinceMapper, imperatorRegionMapper, impGovernor);

		TrySetNameFromGovernorship(governorship, imperatorRegionMapper, country, irProvinces, regionHasMultipleGovernorships, irLocDB, ck3LocDB);
		TrySetAdjectiveFromGovernorship(governorship, country, irLocDB, ck3LocDB);
	}

	private void DetermineCapitalFromImperatorGovernorship(Governorship governorship, ProvinceMapper provinceMapper, ImperatorRegionMapper imperatorRegionMapper, Imperator.Characters.Character impGovernor) {
		// ------------------ determine capital
		var governorProvince = impGovernor.ProvinceId;
		if (governorProvince.HasValue && imperatorRegionMapper.ProvinceIsInRegion(governorProvince.Value, governorship.Region.Id)) {
			foreach (var ck3Prov in provinceMapper.GetCK3ProvinceNumbers(governorProvince.Value)) {
				var foundCounty = parentCollection.GetCountyForProvince(ck3Prov);
				if (foundCounty is not null) {
					CapitalCounty = foundCounty;
					break;
				}
			}
		}
	}

	private void DetermineSuccessionLawsFromImperatorGovernorship(Date governorshipStartDate, string? currentCK3LiegeGov) {
		// Determine successions laws.
		// https://github.com/ParadoxGameConverters/ImperatorToCK3/issues/90#issuecomment-817178552
		OrderedSet<string> successionLaws = [];
		if (currentCK3LiegeGov is not null && currentCK3LiegeGov == "administrative_government") {
			successionLaws.Add("appointment_succession_law");
		} else if (currentCK3LiegeGov is not null && currentCK3LiegeGov == "celestial_government") {
			successionLaws.Add("celestial_appointment_succession_law");
		} else if (currentCK3LiegeGov is not null && currentCK3LiegeGov == "japan_administrative_government") {
			successionLaws.Add("japanese_appointment_succession_law");
		} else if (currentCK3LiegeGov is not null && currentCK3LiegeGov == "meritocratic_government") {
			successionLaws.Add("meritocratic_appointment_succession_law");
		} else {
			successionLaws.Add("high_partition_succession_law");
		}
		History.AddFieldValue(governorshipStartDate,
			"succession_laws",
			"succession_laws",
			successionLaws
		);
	}

	private void SetColorFromImperatorGovernorship(Governorship governorship, Country country) {
		// Determine color.
		var countryColor = country.Color1;
		if (countryColor is not null) {
			var regionColor = governorship.Region.Color;
			if (regionColor is not null && !parentCollection.IsColorUsed(regionColor.Value)) {
				Color1 = regionColor;
			} else {
				Color1 = parentCollection.GetDerivedColor(countryColor.Value);
			}
		}
	}

	private void TrySetAdjectiveFromGovernorship(Governorship governorship, Country country, LocDB irLocDB, CK3LocDB ck3LocDB) {
		var adjKey = $"{Id}_adj";
		if (ck3LocDB.ContainsKey(adjKey)) {
			return;
		}

		bool adjSet = TryToGenerateGovernorshipAdjectiveFromName(governorship, irLocDB, ck3LocDB, adjKey);

		if (!adjSet) {
			adjSet = TryToUseCountryAdjectiveForGovernorshipAdjective(country, ck3LocDB, adjKey);
		}

		if (!adjSet) {
			Logger.Warn($"{Id} needs help with adjective localization!");
		}
	}

	private bool TryToGenerateGovernorshipAdjectiveFromName(Governorship governorship, LocDB irLocDB, CK3LocDB ck3LocDB, string adjKey) {
		CK3LocBlock? nameLocBlock = ck3LocDB.GetLocBlockForKey(Id);
		if (nameLocBlock is null) {
			var irRegionLoc = irLocDB.GetLocBlockForKey(governorship.Region.Id);
			if (irRegionLoc is not null) {
				nameLocBlock = new CK3LocBlock(irRegionLoc.Id, ConverterGlobals.PrimaryLanguage, irRegionLoc);
			}
		}

		if (nameLocBlock is null) {
			return false;
		}

		var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(adjKey);
		adjLocBlock.CopyFrom(nameLocBlock);

		var englishLoc = adjLocBlock["english"];
		if (englishLoc is not null) {
			adjLocBlock["english"] = englishLoc.GetAdjective();
		}

		return true;
	}

	private static bool TryToUseCountryAdjectiveForGovernorshipAdjective(Country country, CK3LocDB ck3LocDB, string adjKey) {
		var ck3Country = country.CK3Title;
		if (ck3Country is null) {
			return false;
		}

		if (!ck3LocDB.TryGetValue($"{ck3Country.Id}_adj", out var countryAdjectiveLocBlock)) {
			return false;
		}

		var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(adjKey);
		adjLocBlock.CopyFrom(countryAdjectiveLocBlock);
		return true;
	}

	private void TrySetGovernmentForTitleFromGovernorship(Governorship governorship, Country country, string? ck3LiegeGovAtGovernorshipStartDate, Date normalizedGovernorshipStartDate, string? currentCK3LiegeGov, Date ck3BookmarkDate) {
		bool govSet = false;
		
		// Set government at the start of the governorship.
		if (ck3LiegeGovAtGovernorshipStartDate is not null) {
			History.AddFieldValue(normalizedGovernorshipStartDate, "government", "government", ck3LiegeGovAtGovernorshipStartDate);
			govSet = true;
		}
		
		// Set the government at the bookmark date.
		if (currentCK3LiegeGov is not null && currentCK3LiegeGov != ck3LiegeGovAtGovernorshipStartDate) {
			History.AddFieldValue(ck3BookmarkDate, "government", "government", currentCK3LiegeGov);
			govSet = true;
		}
		
		if (!govSet) {
			Logger.Warn($"Could not find CK3 government for {country.Tag} governorship of {governorship.Region.Id}!");
		}
	}

	private void TrySetNameFromGovernorship(
		Governorship governorship,
		ImperatorRegionMapper irRegionMapper,
		Country country,
		Imperator.Provinces.ProvinceCollection irProvinces,
		bool regionHasMultipleGovernorships,
		LocDB irLocDB,
		CK3LocDB ck3LocDB
	) {
		if (ck3LocDB.ContainsKey(Id)) {
			return;
		}

		var regionId = governorship.Region.Id;
		irRegionMapper.Regions.TryGetValue(regionId, out var region);
		LocBlock? regionLocBlock = irLocDB.GetLocBlockForKey(regionId);

		bool nameSet = TryToUseAreaNameForGovernorshipName(region, regionHasMultipleGovernorships, country, irLocDB, ck3LocDB);

		if (!nameSet) {
			nameSet = TryToUseMostDevelopedOwnedTerritoryForGovernorshipName(region, regionHasMultipleGovernorships, country, irProvinces, irLocDB, ck3LocDB);
		}
		if (!nameSet) {
			nameSet = TryToUseRegionNameWithCountryAdjectiveForGovernorshipName(governorship, country, regionHasMultipleGovernorships, ck3LocDB, regionLocBlock);
		}
		if (!nameSet) {
			nameSet = TryToUseRegionNameForGovernorshipName(governorship, ck3LocDB, regionLocBlock);
		}
		if (!nameSet && Id.Contains("_IRTOCK3_")) {
			Logger.Warn($"{Id} needs help with localization!");
		}
	}

	private bool TryToUseRegionNameForGovernorshipName(Governorship governorship, CK3LocDB ck3LocDB, LocBlock? regionLocBlock) {
		if (regionLocBlock is not null) {
			Logger.Debug($"Naming {Id} after governorship: {governorship.Region.Id}...");
			var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
			nameLocBlock.CopyFrom(regionLocBlock);
			return true;
		}

		return false;
	}

	private bool TryToUseRegionNameWithCountryAdjectiveForGovernorshipName(Governorship governorship, Country country, bool regionHasMultipleGovernorships, CK3LocDB ck3LocDB, LocBlock? regionLocBlock) {
		// Try to use "<country adjective> <region name>" as governorship name if region has multiple governorships.
		// Example: Mauretania -> Roman Mauretania

		if (regionHasMultipleGovernorships && regionLocBlock is not null) {
			var ck3Country = country.CK3Title;
			if (ck3Country is not null && ck3LocDB.TryGetValue($"{ck3Country.Id}_adj", out var countryAdjectiveLocBlock)) {
				Logger.Debug($"Naming {Id} after governorship with country adjective: {country.Tag} {governorship.Region.Id}...");
				var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
				nameLocBlock.CopyFrom(regionLocBlock);
				nameLocBlock.ModifyForEveryLanguage(countryAdjectiveLocBlock,
					(orig, adj, _) => $"{adj} {orig}"
				);
				return true;
			}
		}

		return false;
	}

	private bool TryToUseMostDevelopedOwnedTerritoryForGovernorshipName(ImperatorRegion? region,
		bool regionHasMultipleGovernorships, Country country, Imperator.Provinces.ProvinceCollection irProvinces, LocDB irLocDB,
		CK3LocDB ck3LocDB) {
		// Try to use the name of most developed owned territory in the region.
		bool nameSet = false;
		if (regionHasMultipleGovernorships && region is not null) {
			var sourceProvince = irProvinces
				.Where(p => region.ContainsProvince(p.Id) && country.Equals(p.OwnerCountry))
				.MaxBy(p => p.CivilizationValue);
			if (sourceProvince is not null && irLocDB.TryGetValue(sourceProvince.Name, out var provinceLocBlock)) {
				Logger.Debug($"Naming {Id} after most developed I:R territory: {sourceProvince.Id}...");
				var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
				nameLocBlock.CopyFrom(provinceLocBlock);
				nameSet = true;

				var adjLocBlock = ck3LocDB.GetOrCreateLocBlock($"{Id}_adj");
				adjLocBlock.CopyFrom(nameLocBlock);
				adjLocBlock.ModifyForEveryLanguage((loc, language) => language == "english" ? loc?.GetAdjective() : loc);
			}
		}

		return nameSet;
	}

	private bool TryToUseAreaNameForGovernorshipName(ImperatorRegion? region, bool regionHasMultipleGovernorships,
		Country country, LocDB irLocDB, CK3LocDB ck3LocDB) {
		bool nameSet = false;
		// If any area in the region is at least 60% owned, use the area name for governorship name.
		if (regionHasMultipleGovernorships && region is not null) {
			Area? potentialSourceArea = null;
			float biggestOwnershipPercentage = 0f;
			foreach (var area in region.Areas) {
				var areaProvinces = area.Provinces;
				if (areaProvinces.Count == 0) {
					continue;
				}
				var controlledProvinces = areaProvinces.Where(p => country.Equals(p.OwnerCountry));
				var ownershipPercentage = (float)controlledProvinces.Count() / areaProvinces.Count;
				if (ownershipPercentage < 0.6) {
					continue;
				}
				if (ownershipPercentage > biggestOwnershipPercentage) {
					potentialSourceArea = area;
					biggestOwnershipPercentage = ownershipPercentage;
				}
			}

			if (potentialSourceArea is not null && irLocDB.TryGetValue(potentialSourceArea.Id, out var areaLocBlock)) {
				Logger.Debug($"Naming {Id} after I:R area {potentialSourceArea.Id} majorly ({biggestOwnershipPercentage:P}) controlled by {country.Tag}...");
				var nameLocBlock = ck3LocDB.GetOrCreateLocBlock(Id);
				nameLocBlock.CopyFrom(areaLocBlock);
				nameSet = true;

				var adjLocBlock = ck3LocDB.GetOrCreateLocBlock($"{Id}_adj");
				adjLocBlock.CopyFrom(nameLocBlock);
				adjLocBlock.ModifyForEveryLanguage((loc, language) => language == "english" ? loc?.GetAdjective() : loc);
			}
		}

		return nameSet;
	}

	public void LoadTitles(BufferedReader reader, ColorFactory colorFactory) {
		var parser = new Parser(implicitVariableHandling: true);
		RegisterKeys(parser, colorFactory);
		parser.ParseStream(reader);

		TrySetCapitalBarony();
	}

	public Date GetDateOfLastHolderChange() {
		var field = History.Fields["holder"];
		var dates = new SortedSet<Date>(field.DateToEntriesDict.Keys);

		return dates.Count > 0 ? dates.Max : new Date(1, 1, 1);
	}

	public HashSet<string> GetAllHolderIds() {
		if (!History.Fields.TryGetValue("holder", out var holderField)) {
			return [];
		}

		var ids = new HashSet<string>();
		var holderEntriesByDate = holderField.DateToEntriesDict.Values;
		foreach (var entries in holderEntriesByDate) {
			foreach (var entry in entries) {
				var holderStrValue = entry.Value.ToString();
				if (holderStrValue is not null) {
					ids.Add(holderStrValue);
				}
			}
		}

		var initialHolderEntries = holderField.InitialEntries;
		foreach (var entry in initialHolderEntries) {
			var value = entry.Value;
			var holderStrValue = value.ToString();
			if (holderStrValue is null) {
				Logger.Warn($"Cannot convert holder {value} of {Id} to string!");
			} else {
				ids.Add(holderStrValue);
			}
		}

		return ids;
	}
	public void SetHolder(Character? character, Date date) {
		var holderId = character is null ? "0" : character.Id;
		History.AddFieldValue(date, "holder", "holder", holderId);
	}

	public void SetDevelopmentLevel(int value, Date date) {
		if (Rank == TitleRank.barony) {
			Logger.Warn($"Cannot set development level to a barony title {Id}!");
			return;
		}
		History.AddFieldValue(date, "development_level", "change_development_level", value);
	}

	private void TrySetAdjectiveLoc(LocDB irLocDB, CountryCollection imperatorCountries, CK3LocDB ck3LocDB) {
		if (ImperatorCountry is null) {
			Logger.Warn($"Cannot set adjective for CK3 title {Id} from null Imperator country!");
			return;
		}

		var adjSet = false;
		var locKey = $"{Id}_adj";

		if (ImperatorCountry.Tag is "PRY" or "SEL" or "MRY") {
			// These tags use customizable loc for adj.
			LocBlock? validatedAdj = ImperatorCountry.Name switch {
				"PRY_DYN" when ImperatorCountry.Monarch?.Family?.Key == "Antigonid" => GetValidatedAdjectiveForCountryWithSpecificMonarchFamily(irLocDB, "get_pry_adj_fetch", "PRY_ADJ", "get_pry_adj_fallback", "Antigonid"),
				"PRY_DYN" => irLocDB.GetLocBlockForKey("get_pry_adj_fallback"),
				"SEL_DYN" when ImperatorCountry.Monarch?.Family?.Key == "Seleukid" => GetValidatedAdjectiveForCountryWithSpecificMonarchFamily(irLocDB, "get_sel_adj_fetch", "SEL_ADJ", "get_sel_adj_fallback", "Seleukid"),
				"SEL_DYN" => irLocDB.GetLocBlockForKey("get_sel_adj_fallback"),
				"MRY_DYN" when ImperatorCountry.Monarch?.Family?.Key == "Maurya" => GetValidatedAdjectiveForCountryWithSpecificMonarchFamily(irLocDB, "get_mry_adj_fetch", "MRY_ADJ", "get_mry_adj_fallback", "Mauryan"),
				"MRY_DYN" => irLocDB.GetLocBlockForKey("get_mry_adj_fallback"),
				_ => null,
			};
			if (validatedAdj is not null) {
				var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(locKey);
				adjLocBlock.CopyFrom(validatedAdj);
				adjSet = true;
			}
		}
		if (!adjSet) {
			var adjOpt = ImperatorCountry.CountryName.GetAdjectiveLocBlock(irLocDB, imperatorCountries);
			if (adjOpt is not null) {
				var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(locKey);
				adjLocBlock.CopyFrom(adjOpt);
				adjSet = true;
			}
		}
		if (!adjSet) {
			adjSet = TryToUseCountryNameAsAdjective(irLocDB, ck3LocDB, locKey);
		}

		if (!adjSet) {
			adjSet = TryToGenerateEnglishAdjectiveFromCountryName(ck3LocDB, locKey);
		}

		if (!adjSet) {
			adjSet = UseUnlocalizedNameAsAdjectiveIfNotEmpty(ck3LocDB, locKey);
		}

		// Give up.
		if (!adjSet) {
			Logger.Warn($"{Id} needs help with localization for adjective! {ImperatorCountry.Name}_adj?");
		}
	}

	private bool UseUnlocalizedNameAsAdjectiveIfNotEmpty(CK3LocDB ck3LocDB, string locKey) {
		string? name = ImperatorCountry?.Name;
		if (string.IsNullOrEmpty(name)) {
			return false;
		}

		Logger.Warn($"Using unlocalized Imperator name {name} as adjective for {Id}!");
		var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(locKey);
		adjLocBlock[ConverterGlobals.PrimaryLanguage] = name;
		return true;
	}

	private bool TryToUseCountryNameAsAdjective(LocDB irLocDB, CK3LocDB ck3LocDB, string locKey) {
		if (ImperatorCountry is null) {
			return false;
		}

		var adjLocalizationMatch = irLocDB.GetLocBlockForKey(ImperatorCountry.Tag);
		if (adjLocalizationMatch is null) {
			return false;
		}

		var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(locKey);
		adjLocBlock.CopyFrom(adjLocalizationMatch);
		return true;
	}

	private bool TryToGenerateEnglishAdjectiveFromCountryName(CK3LocDB ck3LocDB, string locKey) {
		if (!ck3LocDB.TryGetValue(Id, out var nameLocBlock) || nameLocBlock["english"] is not { } name) {
			return false;
		}

		// If name has 3 characters and last 2 characters are digits, it's probably a raw Imperator tag.
		// In that case, we don't want to use it as a base for adjective.
		if (name.Length == 3 && char.IsDigit(name[1]) && char.IsDigit(name[2])) {
			return false;
		}

		var generatedAdjective = name.GetAdjective();
		Logger.Debug($"Generated adjective for country \"{name}\": \"{generatedAdjective}\"");

		var adjLocBlock = ck3LocDB.GetOrCreateLocBlock(locKey);
		adjLocBlock["english"] = generatedAdjective;
		return true;
	}

	[commonItems.Serialization.NonSerialized] public string? CoA { get; private set; }

	[SerializedName("capital")] public string? CapitalCountyId { get; private set; }
	[commonItems.Serialization.NonSerialized]
	public Title? CapitalCounty {
		get {
			if (CapitalCountyId is null) {
				return null;
			}
			if (parentCollection.TryGetValue(CapitalCountyId, out var capitalCounty)) {
				return capitalCounty;
			}
			Logger.Warn($"Capital county {CapitalCountyId} of {Id} not found!");
			return null;
		}

		private set => CapitalCountyId = value?.Id;
	}

	[commonItems.Serialization.NonSerialized] public Country? ImperatorCountry { get; private set; }

	[SerializedName("color")] public Color? Color1 { get; set; }

	private Title? deJureLiege;
	[commonItems.Serialization.NonSerialized]
	public Title? DeJureLiege { // direct de jure liege title
		get => deJureLiege;
		set {
			if (value is not null && value.Rank <= Rank) {
				Logger.Warn($"Cannot set de jure liege {value} to {Id}: rank is not higher!");
				return;
			}
			deJureLiege?.deJureVassals.Remove(Id);
			deJureLiege?.InvalidateCountyProvinceIdsCache();
			deJureLiege = value;
			value?.deJureVassals.AddOrReplace(this);
			value?.InvalidateCountyProvinceIdsCache();
		}
	}
	public Title? GetDeFactoLiege(Date date) { // direct de facto liege title
		var liegeId = GetLiegeId(date);
		if (liegeId is not null && parentCollection.TryGetValue(liegeId, out var liegeTitle)) {
			if (liegeTitle.Id == Id) {
				Logger.Debug($"A title cannot be its own liege! Title: {Id}");
				return null;
			}
			
			if (liegeTitle.Rank <= Rank) {
				Logger.Debug("Liege title's rank is not higher than vassal's! " +
				             $"Title: {Id}, liege: {liegeTitle.Id}");
				return null;
			}
			
			return liegeTitle;
		}

		return null;
	}
	public void SetDeFactoLiege(Title? newLiege, Date date) {
		if (newLiege is not null && newLiege.Rank <= Rank) {
			Logger.Warn($"Cannot set de facto liege {newLiege} to {Id}: rank is not higher!");
			return;
		}

		const string fieldName = "liege";
		if (newLiege is null) {
			History.AddFieldValue(date, fieldName, fieldName, 0);
		} else {
			History.AddFieldValue(date, fieldName, fieldName, newLiege.Id);
		}
	}

	private readonly TitleCollection deJureVassals = [];
	[commonItems.Serialization.NonSerialized]
	public IReadOnlyTitleCollection DeJureVassals => deJureVassals; // DIRECT de jure vassals

	// De jure vassals are output in a stable order: for a county, the capital barony comes first and the
	// rest follow by id. The order of the collection itself depends on the order in which de jure lieges
	// happen to be assigned, and some of that work runs in parallel, so serializing the collection directly
	// would produce a different file on every run.
	// The capital barony has to be first because a county has no "capital" key in CK3: the first barony in
	// the county block is the county capital (see CapitalBaronyId, which is filled the same way when parsing).
	[SerializeOnlyValue]
	public IEnumerable<Title> DeJureVassalsForOutput =>
		deJureVassals
			.OrderBy(vassal => vassal.Id == CapitalBaronyId ? 0 : 1)
			.ThenBy(vassal => vassal.Id, StringComparer.Ordinal);
	public Dictionary<string, Title> GetDeJureVassalsAndBelow() {
		return GetDeJureVassalsAndBelow("bcdkeh");
	}
	public Dictionary<string, Title> GetDeJureVassalsAndBelow(string rankFilter) {
		var rankFilterAsArray = rankFilter.ToCharArray();
		Dictionary<string, Title> deJureVassalsAndBelow = new();
		foreach (var vassalTitle in DeJureVassals) {
			// add the direct part
			if (MatchesRankFilter(vassalTitle.Id, rankFilterAsArray)) {
				deJureVassalsAndBelow[vassalTitle.Id] = vassalTitle;
			}

			// add the "below" part (recursive)
			var belowTitles = vassalTitle.GetDeJureVassalsAndBelow(rankFilter);
			foreach (var (belowTitleName, belowTitle) in belowTitles) {
				if (MatchesRankFilter(belowTitleName, rankFilterAsArray)) {
					deJureVassalsAndBelow[belowTitleName] = belowTitle;
				}
			}
		}

		return deJureVassalsAndBelow;
	}
	public Dictionary<string, Title> GetDeFactoVassals(Date date) { // DIRECT de facto vassals
		return parentCollection.Where(t => t.GetDeFactoLiege(date)?.Id == Id)
			.ToDictionary(t => t.Id, t => t);
	}
	public Dictionary<string, Title> GetDeFactoVassalsAndBelow(Date date) {
		return GetDeFactoVassalsAndBelow(date, "bcdkeh");
	}
	public Dictionary<string, Title> GetDeFactoVassalsAndBelow(Date date, string rankFilter) {
		var rankFilterAsArray = rankFilter.ToCharArray();
		Dictionary<string, Title> deFactoVassalsAndBelow = new();
		foreach (var (vassalTitleName, vassalTitle) in GetDeFactoVassals(date)) {
			// add the direct part
			if (MatchesRankFilter(vassalTitleName, rankFilterAsArray)) {
				deFactoVassalsAndBelow[vassalTitleName] = vassalTitle;
			}

			// add the "below" part (recursive)
			var belowTitles = vassalTitle.GetDeFactoVassalsAndBelow(date, rankFilter);
			foreach (var (belowTitleName, belowTitle) in belowTitles) {
				if (MatchesRankFilter(belowTitleName, rankFilterAsArray)) {
					deFactoVassalsAndBelow[belowTitleName] = belowTitle;
				}
			}
		}
		return deFactoVassalsAndBelow;
	}

	internal Dictionary<string, Title> GetDeFactoVassalsAndBelow(
		string rankFilter,
		IReadOnlyDictionary<string, List<Title>> deFactoVassalsByLiegeId
	) {
		var rankFilterAsArray = rankFilter.ToCharArray();
		var deFactoVassalsAndBelow = new Dictionary<string, Title>();
		AddDeFactoVassalsAndBelow(this, rankFilterAsArray, deFactoVassalsByLiegeId, deFactoVassalsAndBelow);
		return deFactoVassalsAndBelow;
	}

	private static void AddDeFactoVassalsAndBelow(
		Title liege,
		char[] rankFilterAsArray,
		IReadOnlyDictionary<string, List<Title>> deFactoVassalsByLiegeId,
		Dictionary<string, Title> deFactoVassalsAndBelow
	) {
		if (!deFactoVassalsByLiegeId.TryGetValue(liege.Id, out var directVassals)) {
			return;
		}

		foreach (var vassal in directVassals) {
			if (MatchesRankFilter(vassal.Id, rankFilterAsArray)) {
				deFactoVassalsAndBelow[vassal.Id] = vassal;
			}
			AddDeFactoVassalsAndBelow(vassal, rankFilterAsArray, deFactoVassalsByLiegeId, deFactoVassalsAndBelow);
		}
	}

	private static bool MatchesRankFilter(string titleId, char[] rankFilterAsArray) {
		var rankId = StripDynamicPrefix(titleId);
		return rankId.Length > 0 && rankId.IndexOfAny(rankFilterAsArray) == 0;
	}

	internal static string StripDynamicPrefix(string titleId) {
		return titleId.StartsWith("x_", StringComparison.Ordinal) ? titleId[2..] : titleId;
	}

	[commonItems.Serialization.NonSerialized] public bool PlayerCountry { get; private set; }
	[commonItems.Serialization.NonSerialized] public string Id { get; } // e.g. d_latium
	[commonItems.Serialization.NonSerialized] public string Type { get; private set; } = string.Empty;
	[commonItems.Serialization.NonSerialized] public TitleRank Rank { get; private set; } = TitleRank.duchy;
	private string? explicitType;
	[commonItems.Serialization.NonSerialized] public string? ExplicitType => explicitType;
	private bool? landlessOverride;
	[SerializedName("landless")] public bool Landless {
		get => landlessOverride ?? parentCollection.TitleTypes.GetDefinition(Type)?.Landless ?? false;
		private set => landlessOverride = value;
	}
	[SerializedName("require_landless")] public bool? RequireLandless { get; private set; }
	[SerializedName("definite_form")] public bool HasDefiniteForm { get; private set; } = false;

	//This line keeps the Seleucids Seleucid and not "[Dynasty]s"
	[SerializedName("ruler_uses_title_name")] public bool RulerUsesTitleName { get; set; } = false;

	[SerializedName("ai_primary_priority")] public StringOfItem? AIPrimaryPriority { get; private set; }
	[SerializedName("ignore_titularity_for_title_weighting")] public bool? IgnoreTitularityForTitleWeighting { get; private set; }
	[SerializedName("can_create")] public StringOfItem? CanCreate { get; private set; }
	[SerializedName("can_create_on_partition")] public StringOfItem? CanCreateOnPartition { get; private set; }
	[SerializedName("can_destroy")] public StringOfItem? CanDestroy { get; private set; }
	[SerializedName("destroy_if_invalid_heir")] public bool? DestroyIfInvalidHeir { get; set; }
	[SerializedName("destroy_on_succession")] public bool? DestroyOnSuccession { get; set; }
	[SerializedName("no_automatic_claims")] public bool? NoAutomaticClaims { get; set; }
	private bool? nobleFamilyOverride;
	[SerializedName("noble_family")] public bool? NobleFamily {
		get => nobleFamilyOverride ?? parentCollection.TitleTypes.GetDefinition(Type)?.NobleFamily;
		set => nobleFamilyOverride = value;
	}
	[SerializedName("nomad")] public bool? Nomad { get; set; }
	[SerializedName("always_follows_primary_heir")] public bool? AlwaysFollowsPrimaryHeir { get; set; }
	[SerializedName("de_jure_drift_disabled")] public bool? DeJureDriftDisabled { get; set; }
	[SerializedName("can_be_named_after_dynasty")] public bool? CanBeNamedAfterDynasty { get; set; }
	[SerializedName("can_use_nomadic_naming")] public bool? CanUseNomadicNaming { get; set; }
	[SerializedName("male_names")] public List<string>? MaleNames { get; private set; }
	// <culture, loc key>
	[SerializedName("cultural_names")] public Dictionary<string, string>? CulturalNames { get; private set; }
	[SerializedName("allow_domicile")] public bool? AllowDomicile { get; set; }
	[SerializedName("enable_regnal_numbers")] public bool? EnableRegnalNumbers { get; set; }
	[SerializedName("figurehead")] public bool? Figurehead { get; set; }
	[SerializedName("holding_regnal_male_names")] public StringOfItem? HoldingRegnalMaleNames { get; private set; }
	[SerializedName("holding_regnal_female_names")] public StringOfItem? HoldingRegnalFemaleNames { get; private set; }
	[SerializedName("posthumous_regnal_male_names")] public StringOfItem? PosthumousRegnalMaleNames { get; private set; }
	[SerializedName("posthumous_regnal_female_names")] public StringOfItem? PosthumousRegnalFemaleNames { get; private set; }
	[SerializedName("personal_relation_entry")] public StringOfItem? PersonalRelationEntry { get; private set; }
	[SerializedName("personal_relation_vassal")] public StringOfItem? PersonalRelationVassal { get; private set; }
	[SerializedName("disable_regnal_numbers")] public string? DisableRegnalNumbers { get; set; }
	[SerializedName("dlc_feature")] public String? DLCFeature { get; private set; }

	public int? GetOwnOrInheritedDevelopmentLevel(Date date) {
		// Latest date (<= date) takes precedence.
		// If multiple titles have the same date, lowest rank takes precedence.
		// Consider all de jure lieges up to empire level.
		Date? bestDate = null;
		Title? bestTitle = null;
		Title? currentTitle = this;
		bool isFirstTitle = true;
		while (currentTitle is not null && (isFirstTitle || currentTitle.Rank <= TitleRank.empire)) {
			isFirstTitle = false;
			if (currentTitle.History.Fields.TryGetValue("development_level", out var devField)) {
				(Date? entryDate, object? value) = devField.GetLastEntryWithDate(date);
				if (value is not null
					&& (bestDate is null
						|| (entryDate is not null && entryDate > bestDate)
						|| (entryDate == bestDate && currentTitle.Rank < bestTitle?.Rank))) {
					bestDate = entryDate;
					bestTitle = currentTitle;
				}
			}
			currentTitle = currentTitle.DeJureLiege;
		}

		return bestTitle?.GetDevelopmentLevel(bestDate ?? date);
	}

	public ICollection<string> GetSuccessionLaws(Date date) {
		switch (History.GetFieldValue("succession_laws", date)) {
			case null:
				return new SortedSet<string>();
			case ICollection<string> stringCollection:
				return stringCollection;
			case ICollection<object> objectCollection:
				var setToReturn = new SortedSet<string>();
				foreach (var item in objectCollection) {
					var itemStr = item.ToString();
					if (itemStr is null) {
						continue;
					}
					setToReturn.Add(itemStr);
				}
				return setToReturn;
			default:
				return new SortedSet<string>();
		}
	}
	[commonItems.Serialization.NonSerialized] public bool IsCreatedFromImperator { get; private set; } = false;

	private void RegisterKeys(Parser parser, ColorFactory colorFactory) {
		parser.RegisterRegex(Regexes.TitleId, LoadTitlesUnderTitle(colorFactory));
		parser.RegisterKeyword("type", reader => SetExplicitType(reader.GetString()));
		parser.RegisterKeyword("definite_form", reader => HasDefiniteForm = reader.GetBool());
		parser.RegisterKeyword("ruler_uses_title_name", reader => RulerUsesTitleName = reader.GetBool());
		parser.RegisterKeyword("landless", reader => Landless = reader.GetBool());
		parser.RegisterKeyword("require_landless", reader => RequireLandless = reader.GetBool());
		parser.RegisterKeyword("color", LoadTitleColor(colorFactory));
		parser.RegisterKeyword("capital", reader => CapitalCountyId = reader.GetString());
		parser.RegisterKeyword("ai_primary_priority", LoadAiPrimaryPriority);
		parser.RegisterKeyword("ignore_titularity_for_title_weighting", reader => IgnoreTitularityForTitleWeighting = reader.GetBool());
		parser.RegisterKeyword("can_create", reader => CanCreate = reader.GetStringOfItem());
		parser.RegisterKeyword("can_create_on_partition", reader => CanCreateOnPartition = reader.GetStringOfItem());
		parser.RegisterKeyword("can_destroy", reader => CanDestroy = reader.GetStringOfItem());
		parser.RegisterKeyword("province", reader => ProvinceId = reader.GetULong());
		parser.RegisterKeyword("destroy_if_invalid_heir", reader => DestroyIfInvalidHeir = reader.GetBool());
		parser.RegisterKeyword("destroy_on_succession", reader => DestroyOnSuccession = reader.GetBool());
		parser.RegisterKeyword("no_automatic_claims", reader => NoAutomaticClaims = reader.GetBool());
		parser.RegisterKeyword("noble_family", reader => NobleFamily = reader.GetBool());
		parser.RegisterKeyword("nomad", reader => Nomad = reader.GetBool());
		parser.RegisterKeyword("always_follows_primary_heir", reader => AlwaysFollowsPrimaryHeir = reader.GetBool());
		parser.RegisterKeyword("de_jure_drift_disabled", reader => DeJureDriftDisabled = reader.GetBool());
		parser.RegisterKeyword("can_be_named_after_dynasty", reader => CanBeNamedAfterDynasty = reader.GetBool());
		parser.RegisterKeyword("can_use_nomadic_naming", reader => CanUseNomadicNaming = reader.GetBool());
		parser.RegisterKeyword("male_names", reader => MaleNames = reader.GetStrings());
		parser.RegisterKeyword("cultural_names", reader => CulturalNames = reader.GetAssignmentsAsDict());
		parser.RegisterKeyword("allow_domicile", reader => AllowDomicile = reader.GetBool());
		parser.RegisterKeyword("enable_regnal_numbers", reader => EnableRegnalNumbers = reader.GetBool());
		parser.RegisterKeyword("figurehead", reader => Figurehead = reader.GetBool());
		parser.RegisterKeyword("holding_regnal_male_names", reader => HoldingRegnalMaleNames = reader.GetStringOfItem());
		parser.RegisterKeyword("holding_regnal_female_names", reader => HoldingRegnalFemaleNames = reader.GetStringOfItem());
		parser.RegisterKeyword("posthumous_regnal_male_names", reader => PosthumousRegnalMaleNames = reader.GetStringOfItem());
		parser.RegisterKeyword("posthumous_regnal_female_names", reader => PosthumousRegnalFemaleNames = reader.GetStringOfItem());
		parser.RegisterKeyword("personal_relation_entry", reader => PersonalRelationEntry = reader.GetStringOfItem());
		parser.RegisterKeyword("personal_relation_vassal", reader => PersonalRelationVassal = reader.GetStringOfItem());
		parser.RegisterKeyword("disable_regnal_numbers", reader => DisableRegnalNumbers = reader.GetString());
		parser.RegisterKeyword("dlc_feature", reader => DLCFeature = reader.GetString());

		parser.RegisterRegex(CommonRegexes.Catchall, (reader, token) => {
			IgnoredTokens.Add(token);
			ParserHelpers.IgnoreItem(reader);
		});
	}

	private Del LoadTitlesUnderTitle(ColorFactory colorFactory)
	{
		return (reader, titleNameStr) => {
			// Pull the titles beneath this one and add them to the lot.
			// A title can be defined in multiple files, in that case merge the definitions.
			if (parentCollection.TryGetValue(titleNameStr, out var childTitle)) {
				childTitle.LoadTitles(reader, colorFactory);
			} else {
				childTitle = parentCollection.Add(titleNameStr);
				childTitle.LoadTitles(reader, colorFactory);
			}

			if (childTitle.Rank == TitleRank.barony && string.IsNullOrEmpty(CapitalBaronyId)) {
				// title is a barony, and no other barony has been found in this scope yet
				CapitalBaronyId = childTitle.Id;
			}
			
			childTitle.DeJureLiege = this;
		};
	}

	private void LoadAiPrimaryPriority(BufferedReader reader) {
		var stringOfItem = reader.GetStringOfItem();

		// Drop ai_primary_priority blocks that contain references to specific dynasties or characters.
		var str = stringOfItem.ToString();
		if (str.Contains("dynasty:") || str.Contains("character:")) {
			return;
		}

		AIPrimaryPriority = stringOfItem;
	}

	private SimpleDel LoadTitleColor(ColorFactory colorFactory) {
		return reader => {
			try {
				Color1 = colorFactory.GetColor(reader);
			} catch (ArgumentException e) {
				Logger.Warn($"{e.Message} - defaulting to black");
				Color1 = new Color(0, 0, 0);
			}
		};
	}

	private void TrySetCapitalBarony() {
		if (Rank != TitleRank.county) {
			return;
		}

		foreach (var deJureVassal in DeJureVassals) {
			if (deJureVassal.ProvinceId is null) {
				continue;
			}
			ulong baronyProvinceId = (ulong)deJureVassal.ProvinceId;

			if (deJureVassal.Id == CapitalBaronyId) {
				CapitalBaronyProvinceId = baronyProvinceId;
				break;
			}
		}
	}

	internal void ClearHolderSpecificHistory() {
		History.Fields.Remove("holder");
		History.Fields.Remove("government");
		History.Fields.Remove("liege");
	}

	/// <summary>
	/// Clears all history that would set up a religious title holder, government, liege,
	/// title-specific effects, or clerical region association.
	/// </summary>
	internal void ClearReligiousTitleHistory() {
		ClearHolderSpecificHistory();
		History.Fields.Remove("effects");
		History.Fields.Remove("clerical_region");
	}

	[commonItems.Serialization.NonSerialized] public History History { get; } = new();

	private void SetRank() {
		Rank = GetRankForId(Id);
	}

	private void SetTypeFromId() {
		Type = parentCollection.TitleTypes.GetTypeForId(Id);
	}

	private void SetExplicitType(string typeId) {
		explicitType = typeId;
		if (Type == typeId) {
			return;
		}
		Type = typeId;
		parentCollection.InvalidateCaches();
	}

	private void SetTypeInternal(string typeId, string? explicitTypeId) {
		Type = typeId;
		explicitType = explicitTypeId;
	}

	public async Task OutputHistory(StreamWriter writer) {
		var sb = new StringBuilder();
		sb.Append(Id).AppendLine("={");
		if (!History.AppendSerialized(sb, "\t", withBraces: false)) {
			// doesn't need to be output
			return;
		}
		sb.AppendLine("}");
		await writer.WriteAsync(sb);
	}

	public HashSet<ulong> GetProvincesInCountry(Date date) {
		var holderId = GetHolderId(date);
		var heldCounties = new List<Title>(
			parentCollection.Where(t => t.GetHolderId(date) == holderId && t.Rank == TitleRank.county)
		);
		var heldProvinces = new HashSet<ulong>();
		// add directly held counties
		foreach (var county in heldCounties) {
			heldProvinces.UnionWith(county.CountyProvinceIds);
		}
		// add vassals' counties
		foreach (var vassal in GetDeFactoVassalsAndBelow(date).Values) {
			var vassalHolderId = vassal.GetHolderId(date);
			if (vassalHolderId == "0") {
				Logger.Warn($"Player title {Id}'s vassal {vassal} has 0 holder!");
				continue;
			}
			var heldVassalCounties = new List<Title>(
				parentCollection.Where(t => t.GetHolderId(date) == vassalHolderId && t.Rank == TitleRank.county)
			);
			foreach (var vassalCounty in heldVassalCounties) {
				heldProvinces.UnionWith(vassalCounty.CountyProvinceIds);
			}
		}
		return heldProvinces;
	}

	[commonItems.Serialization.NonSerialized] public static IgnoredKeywordsSet IgnoredTokens { get; } = new();

	// used by kingdom titles only
	public bool KingdomContainsProvince(ulong provinceId) {
		if (Rank != TitleRank.kingdom) {
			return false;
		}

		foreach (var vassal in DeJureVassals) {
			if (vassal.Rank == TitleRank.duchy && vassal.DuchyContainsProvince(provinceId)) {
				return true;
			}
		}
		
		return false;
	}

	// used by duchy titles only
	public bool DuchyContainsProvince(ulong provinceId) {
		if (Rank != TitleRank.duchy) {
			return false;
		}

		foreach (var vassal in DeJureVassals) {
			if (vassal.Rank == TitleRank.county && vassal.CountyProvinceIds.Contains(provinceId)) {
				return true;
			}
		}
		
		return false;
	}

	public Title GetTopRealm(Date date) {
		var titleToReturn = this;
		var dfLiege = GetDeFactoLiege(date);
		while (dfLiege is not null) {
			titleToReturn = dfLiege;
			dfLiege = dfLiege.GetDeFactoLiege(date);
		}
		
		return titleToReturn;
	}
	public Title? GetRealmOfRank(TitleRank realmRank, Date ck3BookmarkDate) {
		return GetRealmOfRank(realmRank, ck3BookmarkDate, titlesByHolderId: null);
	}

	/// <summary>
	/// Looks up the realm of the given rank for the title's holder.
	/// </summary>
	/// <param name="titlesByHolderId">
	/// Optional index of holder ID to the titles held by that holder, in collection order.
	/// When supplied, the search for higher titles of the holder avoids scanning the whole
	/// title collection; the results are identical because the index preserves collection order.
	/// </param>
	internal Title? GetRealmOfRank(TitleRank realmRank, Date ck3BookmarkDate,
		IReadOnlyDictionary<string, List<Title>>? titlesByHolderId) {
		var holderId = GetHolderId(ck3BookmarkDate);
		if (holderId == "0") {
			return null;
		}

		if (realmRank == Rank) {
			return this;
		}

		// case: title is not independent
		var dfLiege = GetDeFactoLiege(ck3BookmarkDate);
		while (dfLiege is not null) { // title is not independent
			if (dfLiege.Rank == realmRank) {
				return dfLiege;
			}
			dfLiege = dfLiege.GetDeFactoLiege(ck3BookmarkDate);
		}

		// case: title is independent
		var higherTitlesOfHolder = new List<Title>();
		TitleRank? highestTitleRank = null;
		IEnumerable<Title> candidateTitles;
		if (titlesByHolderId is null) {
			candidateTitles = parentCollection;
		} else if (!titlesByHolderId.TryGetValue(holderId, out var titlesHeldByHolder)) {
			return null;
		} else {
			candidateTitles = titlesHeldByHolder;
		}
		foreach (var title in candidateTitles) {
			if (title.Rank <= Rank) {
				continue;
			}
			if (titlesByHolderId is null && title.GetHolderId(ck3BookmarkDate) != holderId) {
				continue;
			}
			higherTitlesOfHolder.Add(title);
			if (highestTitleRank is null || title.Rank > highestTitleRank) {
				highestTitleRank = title.Rank;
			}
		}
		if (highestTitleRank is null) {
			return null;
		}
		foreach (var title in higherTitlesOfHolder) {
			if (title.Rank != highestTitleRank) {
				continue;
			}

			if (title.Rank == realmRank) {
				return title;
			}
			var realm = title.GetRealmOfRank(realmRank, ck3BookmarkDate, titlesByHolderId);
			if (realm is not null) {
				return realm;
			}
		}

		return null;
	}

	internal Title? GetDeJureLiegeOfRank(TitleRank rank) {
		// For rank equal to the title's rank, return the title itself.
		if (Rank == rank) {
			return this;
		}
		if (DeJureLiege is null) {
			return null;
		}
		return DeJureLiege.GetDeJureLiegeOfRank(rank);
	}

	public static TitleRank GetRankForId(string titleId) {
		var rankId = StripDynamicPrefix(titleId);
		if (rankId.Length == 0) {
			throw new FormatException($"Title {titleId}: unknown rank!");
		}
		var firstChar = rankId[0];
		return firstChar switch {
			'b' => TitleRank.barony,
			'c' => TitleRank.county,
			'd' => TitleRank.duchy,
			'k' => TitleRank.kingdom,
			'e' => TitleRank.empire,
			'h' => TitleRank.hegemony,
			_ => throw new FormatException($"Title {titleId}: unknown rank!")
		};
	}

	private void AppointCourtierPositionsFromImperator(Dictionary<string, string[]> courtPositionToSourcesDict,
		List<OfficeJob> convertibleJobs,
		HashSet<string> alreadyEmployedCharacters,
		Character ck3Ruler,
		Date irSaveDate) {
		Dictionary<string, int> heldTitlesPerCharacterCache = [];

		foreach (var (ck3Position, sources) in courtPositionToSourcesDict) {
			// The order of I:R source position types is important - the first filled one found will be used.
			foreach (var sourceOfficeType in sources) {
				var job = convertibleJobs.Find(o => o.OfficeType == sourceOfficeType);
				if (job is null) {
					continue;
				}

				var ck3Official = job.Character.CK3Character;
				if (ck3Official is null || alreadyEmployedCharacters.Contains(ck3Official.Id)) {
					continue;
				}

				// A ruler cannot be their own courtier.
				if (ck3Official.Id == ck3Ruler.Id) {
					continue;
				}

				if (!heldTitlesPerCharacterCache.TryGetValue(ck3Official.Id, out int value)) {
					value = parentCollection.Count(t => t.GetHolderId(irSaveDate) == ck3Official.Id);
					heldTitlesPerCharacterCache[ck3Official.Id] = value;
				}
				// A potential courtier must not be a ruler.
				if (value > 0) {
					continue;
				}

				// For cave_hermit_court_position, lifestyle_mystic trait is required.
				if (ck3Position == "cave_hermit_court_position" && !ck3Official.BaseTraits.Contains("lifestyle_mystic")) {
					continue;
				}

				var courtPositionEffect = new StringOfItem($$"""
					{
						character:{{ck3Official.Id}} = {
							if = {
								limit = { prev = { NOT = { is_employer_of = character:{{ck3Official.Id}} } } }
								set_employer = prev
							}
						}
						appoint_court_position = {
						    recipient = character:{{ck3Official.Id}}
						    court_position = {{ck3Position}}
						}
					}
				""");
				ck3Ruler.History.AddFieldValue(irSaveDate, "effects", "effect", courtPositionEffect);

				// One character should only hold one CK3 position.
				convertibleJobs.Remove(job);
				alreadyEmployedCharacters.Add(ck3Official.Id);

				break;
			}
		}
	}

	private void AppointCouncilMembersFromImperator(ReligionCollection religionCollection,
		Dictionary<string, string[]> councilPositionToSourcesDict,
		List<OfficeJob> convertibleJobs,
		HashSet<string> alreadyEmployedCharacters,
		Character ck3Ruler,
		Date irSaveDate) {
		Dictionary<string, int> heldTitlesPerCharacterCache = [];

		foreach (var (ck3Position, sources) in councilPositionToSourcesDict) {
			// The order of I:R source position types is important - the first filled one found will be used.
			foreach (var sourceOfficeType in sources) {
				var job = convertibleJobs.Find(o => o.OfficeType == sourceOfficeType);
				if (job is null) {
					continue;
				}

				var ck3Official = job.Character.CK3Character;
				if (ck3Official is null || alreadyEmployedCharacters.Contains(ck3Official.Id)) {
					continue;
				}

				// A ruler cannot be their own councillor.
				if (ck3Official.Id == ck3Ruler.Id) {
					continue;
				}

				if (!heldTitlesPerCharacterCache.TryGetValue(ck3Official.Id, out int heldTitlesCount)) {
					heldTitlesCount = parentCollection.Count(t => t.GetHolderId(irSaveDate) == ck3Official.Id);
					heldTitlesPerCharacterCache[ck3Official.Id] = heldTitlesCount;
				}

				if (ck3Position == "councillor_court_chaplain") {
					if (!CanAppointAsCourtChaplain(religionCollection, ck3Ruler, ck3Official, irSaveDate, heldTitlesCount)) {
						continue;
					}
				} else if (ck3Position == "councillor_steward" || ck3Position == "councillor_chancellor" || ck3Position == "councillor_marshal") {
					if (!CanAppointAsStewardChancellorMarshal(religionCollection, ck3Ruler, ck3Official, irSaveDate, heldTitlesCount)) {
						continue;
					}
				}

				// We only need to set the employer when the council member is landless.
				if (heldTitlesCount == 0) {
					ck3Official.History.AddFieldValue(irSaveDate, "employer", "employer", ck3Ruler.Id);
				}
				ck3Official.History.AddFieldValue(irSaveDate, "council_position", "give_council_position", ck3Position);

				// One character should only hold one CK3 position.
				convertibleJobs.Remove(job);
				alreadyEmployedCharacters.Add(ck3Official.Id);

				break;
			}
		}
	}

	private static bool CanAppointAsCourtChaplain(ReligionCollection religionCollection, Character ck3Ruler, Character ck3Official, Date irSaveDate, int heldTitlesCount) {
		// Court chaplains need to have the same faith as the ruler.
		var rulerFaithId = ck3Ruler.GetFaithId(irSaveDate);
		if (rulerFaithId is null || rulerFaithId != ck3Official.GetFaithId(irSaveDate)) {
			return false;
		}

		// If the faith has Disallowed Clerical Marriage, don't allow married court chaplains.
		var rulerFaith = religionCollection.GetFaith(rulerFaithId);
		if (rulerFaith is null) {
			return false;
		}
		if (rulerFaith.HasDoctrine("doctrine_clerical_marriage_disallowed")) {
			if (ck3Official.GetSpouseIds(irSaveDate).Count > 0) {
				return false;
			}
		}

		// If the court faith has doctrine_theocracy_temporal (Theocratic Clerical Tradition), the court chaplain should
		// be either theocratic or landless.
		// For the purpose of the conversion, we simply require them to be landless.
		if (rulerFaith.HasDoctrine("doctrine_theocracy_temporal")) {
			if (heldTitlesCount > 0) {
				return false;
			}
		}
		
		// Skip if the faith doesn't allow the character's gender to be clergy.
		var clericalGenderDoctrines = rulerFaith.GetDoctrineIdsForDoctrineGroupId("doctrine_clerical_gender");
		if (clericalGenderDoctrines.Count != 0) {
			if (clericalGenderDoctrines.Contains("doctrine_clerical_gender_female_only") && !ck3Official.Female) {
				return false;
			}
			if (clericalGenderDoctrines.Contains("doctrine_clerical_gender_male_only") && ck3Official.Female) {
				return false;
			}
		}

		return true;
	}

	private static bool CanAppointAsStewardChancellorMarshal(ReligionCollection religionCollection, Character ck3Ruler, Character ck3Official, Date irSaveDate, int heldTitlesCount) {
		// Unless they are rulers, stewards, chancellors and marshals need to have the dominant gender of the faith.
		if (heldTitlesCount == 0) {
			var courtFaith = ck3Ruler.GetFaithId(irSaveDate);
			if (courtFaith is not null) {
				var dominantGenderDoctrines = religionCollection.GetFaith(courtFaith)?
					.GetDoctrineIdsForDoctrineGroupId("doctrine_gender");
				if (dominantGenderDoctrines is null) {
					return false;
				}
				if (dominantGenderDoctrines.Contains("doctrine_gender_male_dominated") && ck3Official.Female) {
					return false;
				}
				if (dominantGenderDoctrines.Contains("doctrine_gender_female_dominated") && !ck3Official.Female) {
					return false;
				}
			}
		}

		return true;
	}

	// used by county titles only
	[commonItems.Serialization.NonSerialized] public IReadOnlyList<ulong> CountyProvinceIds {
		get {
			// Cached because this property is queried per province in hot loops
			// (outputters, region checks). Invalidated when de jure vassals change.
			// Immutable, so callers cannot corrupt the cached state.
			cachedCountyProvinceIds ??= BuildCountyProvinceIds();
			return cachedCountyProvinceIds.Value;
		}
	}
	private ImmutableArray<ulong>? cachedCountyProvinceIds;

	private ImmutableArray<ulong> BuildCountyProvinceIds() {
		var builder = ImmutableArray.CreateBuilder<ulong>();
		foreach (var vassal in deJureVassals) {
			if (vassal.Rank == TitleRank.barony && vassal.ProvinceId.HasValue) {
				builder.Add(vassal.ProvinceId.Value);
			}
		}
		return builder.ToImmutable();
	}

	private void InvalidateCountyProvinceIdsCache() {
		cachedCountyProvinceIds = null;
	}
	[commonItems.Serialization.NonSerialized] private string CapitalBaronyId { get; set; } = string.Empty; // used when parsing inside county to save first barony
	[commonItems.Serialization.NonSerialized] public ulong? CapitalBaronyProvinceId { get; private set; } // county barony's province; 0 is not a valid barony ID

	// used by barony titles only
	[SerializedName("province")] public ulong? ProvinceId { get; private set; } // province is area on map. b_barony is its corresponding title.

	public void RemoveHistoryPastDate(Date ck3BookmarkDate) {
		History.RemoveHistoryPastDate(ck3BookmarkDate);
	}
}