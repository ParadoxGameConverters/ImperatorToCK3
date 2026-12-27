using commonItems;
using commonItems.Collections;
using commonItems.Colors;
using commonItems.Exceptions;
using commonItems.Mods;
using ImperatorToCK3.CK3.Armies;
using ImperatorToCK3.CK3.Characters;
using ImperatorToCK3.CK3.Cultures;
using ImperatorToCK3.CK3.Dynasties;
using ImperatorToCK3.CK3.Legends;
using ImperatorToCK3.CK3.Provinces;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.CommonUtils.Map;
using ImperatorToCK3.Imperator.Countries;
using ImperatorToCK3.Imperator.Diplomacy;
using ImperatorToCK3.Imperator.Jobs;
using ImperatorToCK3.Mappers.CoA;
using ImperatorToCK3.Mappers.Culture;
using ImperatorToCK3.Mappers.DeathReason;
using ImperatorToCK3.Mappers.Government;
using ImperatorToCK3.Mappers.HolySiteEffect;
using ImperatorToCK3.Mappers.Nickname;
using ImperatorToCK3.Mappers.Province;
using ImperatorToCK3.Mappers.Region;
using ImperatorToCK3.Mappers.Religion;
using ImperatorToCK3.Mappers.SuccessionLaw;
using ImperatorToCK3.Mappers.TagTitle;
using ImperatorToCK3.Mappers.Trait;
using ImperatorToCK3.Mappers.War;
using ImperatorToCK3.Mappers.UnitType;
using ImperatorToCK3.Outputter;
using log4net.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Open.Collections;
using DiplomacyDB = ImperatorToCK3.CK3.Diplomacy.DiplomacyDB;
using System.Collections.Frozen;

namespace ImperatorToCK3.CK3;

internal sealed class World {
	public OrderedSet<Mod> LoadedMods { get; } = [];
	public ModFilesystem ModFS { get; }
	public CK3LocDB LocDB { get; } = [];
	private ScriptValueCollection ScriptValues { get; } = new();
	public NamedColorCollection NamedColors { get; } = new();
	public CharacterCollection Characters { get; } = new();
	public DynastyCollection Dynasties { get; } = [];
	public HouseCollection DynastyHouses { get; } = [];
	public ProvinceCollection Provinces { get; } = new();
	public Title.LandedTitles LandedTitles { get; } = new();
	public PillarCollection CulturalPillars { get; private set; } = null!;
	public CultureCollection Cultures { get; private set; } = null!;
	public ReligionCollection Religions { get; }
	public IdObjectCollection<string, MenAtArmsType> MenAtArmsTypes { get; } = new();
	public MapData MapData { get; private set; } = null!;
	public List<Wars.War> Wars { get; } = [];
	public LegendSeedCollection LegendSeeds { get; } = [];
	public DiplomacyDB Diplomacy { get; } = new();

	public CK3RegionMapper CK3RegionMapper { get; }

	internal CoaMapper CK3CoaMapper { get; private set; } = null!;
	private readonly List<string> enabledDlcFlags = [];
	private bool imperatorChristianityExists;

	/// <summary>
	/// Date based on I:R save date, but normalized for CK3 purposes.
	/// </summary>
	public Date CorrectedDate { get; private set; } = new Date(2, 1, 1); // overwritten by DetermineCK3BookmarkDate

	public void ConvertFaithHistoryToRites() {
		Logger.Info("Converting faith history entries to rites...");
		foreach (var character in Characters) {
			Religions.ConvertFaithHistoryToRites(character.History);
		}
		foreach (var province in Provinces) {
			Religions.ConvertFaithHistoryToRites(province.History);
		}
	}

	internal World(Imperator.World impWorld, Configuration config) {
		Logger.Info("*** Hello CK3, let's get painting. ***");

		warMapper.DetectUnmappedWarGoals(impWorld.ModFS);

		DetermineCK3Dlcs(config);
		LoadAndDetectCK3Mods(config);

		// Now that the CK3 mods are detected, we can build a collection of variables for Liquid files.
		var liquidVariables = config.GetLiquidVariables();

		// Initialize fields that depend on other fields.
		Religions = new ReligionCollection(LandedTitles);

		DetermineCK3BookmarkDate(impWorld, config);

		// Recreate output mod folder.
		string outputModPath = Path.Join("output", config.OutputModName);
		WorldOutputter.ClearOutputModFolder(outputModPath);
		WorldOutputter.CreateModFolder(outputModPath);
		// This will also convert all Liquid templates into simple text files.
		WorldOutputter.CopyBlankModFilesToOutput(outputModPath, liquidVariables);

		// Include a fake mod pointing to blankMod in the output folder.
		LoadedMods.Add(new Mod("blankMod", outputModPath));
		ModFS = new ModFilesystem(Path.Combine(config.CK3Path, "game"), LoadedMods);

		var ck3Defines = new Defines();
		ck3Defines.LoadDefines(ModFS);

		ColorFactory ck3ColorFactory = new();
		// Now that we have the mod filesystem, we can initialize the localization database.
		Parallel.Invoke(
			() => LoadCorrectProvinceMappingsFile(impWorld, config), // Depends on loaded mods.
			() => {
				LocDB.LoadLocFromModFS(ModFS, config.GetActiveCK3ModFlags());
				Logger.IncrementProgress();
			},
			() => ScriptValues.LoadScriptValues(ModFS, ck3Defines),
			() => {
				NamedColors.LoadNamedColors("common/named_colors", ModFS);
				ck3ColorFactory.AddNamedColorDict(NamedColors);
			},
			() => {
				Logger.Info("Loading map data...");
				MapData = new MapData(ModFS);
			},
			() => CK3CoaMapper = new(ModFS),
			() => {
				// Modify some CK3 and mod files and put them in the output before we start outputting anything.
				FileTweaker.ModifyAndRemovePartsOfFiles(ModFS, outputModPath, config).Wait();
			}
		);

		var ck3ModFlags = config.GetCK3ModFlags();
		
		Parallel.Invoke(
			() => provinceMapper.DetectInvalidMappings(impWorld.MapData, MapData), // depends on ProvinceMapper and MapData
			() => { // depends on ck3ColorFactory and CulturalPillars
				// Load CK3 cultures from CK3 mod filesystem.
				Logger.Info("Loading cultural pillars...");
				CulturalPillars = new(ck3ColorFactory, ck3ModFlags);
				CulturalPillars.LoadPillars(ModFS, ck3ModFlags);
				Logger.Info("Loading converter cultural pillars...");
				CulturalPillars.LoadConverterPillars("configurables/cultural_pillars", ck3ModFlags, liquidVariables);
				Cultures = new CultureCollection(ck3ColorFactory, CulturalPillars, ck3ModFlags);
				Cultures.LoadNameLists(ModFS);
				Cultures.LoadInnovationIds(ModFS);
				Cultures.LoadCultures(ModFS);
				Cultures.LoadConverterCultures("configurables/converter_cultures.txt");
				Cultures.WarnAboutCircularParents();
				Logger.IncrementProgress();
			},
			() => LoadMenAtArmsTypes(ModFS, ScriptValues), // depends on ScriptValues
			() => { // depends on LocDB and CK3CoaMapper
					// Load vanilla CK3 landed titles and their history
				LandedTitles.LoadTitles(ModFS, LocDB, ck3ColorFactory);

				if (config.StaticDeJure) {
					Logger.Info("Setting static de jure kingdoms and empires...");

					Title.LandedTitles overrideTitles = [];
					overrideTitles.LoadStaticTitles(ck3ColorFactory);
					LandedTitles.CarveTitles(overrideTitles);

					Logger.IncrementProgress();
				}

				LandedTitles.SetCoatsOfArms(CK3CoaMapper);

				LandedTitles.LoadHistory(config, ModFS);
				LandedTitles.LoadCulturalNamesFromConfigurables();
			}
		);

		// Load regions.
		CK3RegionMapper = new CK3RegionMapper(ModFS, LandedTitles);
		LandedTitles.LogInvalidClericalRegions(CK3RegionMapper, config.CK3BookmarkDate);
		imperatorRegionMapper = impWorld.ImperatorRegionMapper;

		CultureMapper cultureMapper = null!;
		TraitMapper traitMapper = null!;
		DNAFactory dnaFactory = null!;
		Parallel.Invoke(
			() => { // depends on ck3ColorFactory and landed titles being loaded 
					// Load CK3 religions from game and blankMod.
					// Holy sites need to be loaded after landed titles.
				Religions.LoadDoctrines(ModFS);
				Logger.Info("Loaded CK3 doctrines.");
				Religions.LoadConverterHolySites("configurables/converter_holy_sites.txt");
				Logger.Info("Loaded converter holy sites.");
				Religions.LoadHolySites(ModFS);
				Logger.Info("Loaded CK3 holy sites.");
				Logger.Info("Loading religions from CK3 game and mods...");
				Religions.LoadReligions(ModFS, ck3ColorFactory);
				Logger.Info("Loaded CK3 religions.");
				Logger.IncrementProgress();
				Logger.Info("Loading converter religions...");
				Religions.LoadConverterReligions("configurables/converter_religions.liquid", ck3ColorFactory, liquidVariables);
				Logger.Info("Loaded converter religions.");
				Logger.Info("Loading converter faiths...");
				Religions.LoadConverterFaiths("configurables/converter_faiths.liquid", ck3ColorFactory, liquidVariables);
				Logger.Info("Loaded converter faiths.");
				Logger.IncrementProgress();
				Logger.Info("Loading converter rites...");
				Religions.LoadConverterRites("configurables/converter_rites.liquid", ck3ColorFactory, liquidVariables);
				Logger.Info("Loaded converter rites.");
				Religions.RemoveChristianAndIslamicSyncretismFromAllFaiths();
				// Now that all the faiths are loaded, remove liege entries from the history of religious head titles.
				LandedTitles.RemoveLiegeEntriesFromReligiousHeadHistory(Religions);

				Religions.LoadReplaceableHolySites("configurables/replaceable_holy_sites.txt");
				Logger.Info("Loaded replaceable holy sites.");
			},

			() => cultureMapper = new CultureMapper(imperatorRegionMapper, CK3RegionMapper, Cultures),

			() => {
				traitMapper = new("configurables/trait_map.txt", ModFS);
				traitMapper.LogUnmappedImperatorTraits(impWorld.ModFS);
			},

			() => {
				Logger.Info("Initializing DNA factory...");
				dnaFactory = new(impWorld.ModFS, ModFS);
				Logger.IncrementProgress();
			},

			() => {
				Characters.LoadCK3Characters(ModFS, config.CK3BookmarkDate);
				Logger.IncrementProgress();
			}
		);

		var religionMapper = new ReligionMapper(Religions, imperatorRegionMapper, CK3RegionMapper);

		// CK3 1.20+ character history uses rite instead of faith.
		foreach (var character in Characters) {
			Religions.ResolveRiteIdsInFaithHistory(character.History);
		}

		Parallel.Invoke(
			() => Cultures.ImportTechnology(impWorld.Countries, cultureMapper, provinceMapper, impWorld.InventionsDB, impWorld.LocDB, liquidVariables),

			() => { // depends on religionMapper
					// Check if all I:R religions have a base mapping.
				foreach (var irReligion in impWorld.Religions) {
					var baseMapping = religionMapper.Match(irReligion.Id, null, null, null, null, config);
					if (baseMapping is null) {
						string religionStr = "ID: " + irReligion.Id;
						var localizedName = impWorld.LocDB.GetLocBlockForKey(irReligion.Id)?["english"];
						if (localizedName is not null) {
							religionStr += $", name: {localizedName}";
						}
						Logger.Warn($"No base mapping found for I:R religion {religionStr}!");
					}
				}
			},
			() => { // depends on cultureMapper
					// Check if all I:R cultures have a base mapping.
				foreach (var irCultureGroup in impWorld.CulturesDB) {
					foreach (var irCulture in irCultureGroup) {
						var baseMapping = cultureMapper.Match(irCulture.Id, null, null, null);
						if (baseMapping is null) {
							string cultureStr = "ID: " + irCulture.Id;
							var localizedName = impWorld.LocDB.GetLocBlockForKey(irCulture.Id)?["english"];
							if (localizedName is not null) {
								cultureStr += $", name: {localizedName}";
							}
							Logger.Warn($"No base mapping found for I:R culture {cultureStr}!");
						}
					}
				}
			},
			() => { // depends on TraitMapper and CK3 characters being loaded
				Characters.RemoveUndefinedTraits(traitMapper);
			}
		);

		Characters.ImportImperatorCharacters(
			impWorld,
			religionMapper,
			cultureMapper,
			Cultures,
			traitMapper,
			nicknameMapper,
			provinceMapper,
			deathReasonMapper,
			dnaFactory,
			LocDB,
			impWorld.EndDate,
			config
		);
		// Now that we have loaded all characters, we can mark some of them as non-removable.
		Characters.LoadCharacterIDsToPreserve(config.CK3BookmarkDate);
		ClearFeaturedCharactersDescriptions(config.CK3BookmarkDate);

		Dynasties.LoadCK3Dynasties(ModFS);
		// Now that we have loaded all dynasties from CK3, we can remove invalid dynasty IDs from character history.
		Characters.RemoveInvalidDynastiesFromHistory(Dynasties);
		Dynasties.ImportImperatorFamilies(impWorld, cultureMapper, impWorld.LocDB, LocDB, CorrectedDate);
		DynastyHouses.LoadCK3Houses(ModFS);

		GovernmentMapper governmentMapper = InitializeGovernmentMapper();

		SuccessionLawMapper successionLawMapper = new("configurables/succession_law_map.liquid", liquidVariables);
		List<KeyValuePair<Country, Dependency?>> countyLevelCountries = [];
		LandedTitles.ImportImperatorCountries(
			impWorld.Countries,
			impWorld.Dependencies,
			tagTitleMapper,
			impWorld.LocDB,
			LocDB,
			provinceMapper,
			impWorld.CoaMapper,
			governmentMapper,
			successionLawMapper,
			definiteFormMapper,
			religionMapper,
			cultureMapper,
			nicknameMapper,
			Characters,
			CorrectedDate,
			config,
			countyLevelCountries,
			enabledDlcFlags
		);

		// Now we can deal with provinces since we know to whom to assign them. We first import vanilla province data.
		// Some of it will be overwritten, but not all.
		Provinces.ImportVanillaProvinces(ModFS, MapData.ProvinceDefinitions, Religions, Cultures);

		// Next we import Imperator provinces and translate them on top of a significant part of all imported provinces.
		Provinces.ImportImperatorProvinces(impWorld, MapData, LandedTitles, cultureMapper, religionMapper, provinceMapper, CorrectedDate, config);
		Provinces.LoadPrehistory();

		var countyLevelGovernorships = new List<Governorship>();
		LandedTitles.ImportImperatorGovernorships(
			impWorld,
			Provinces,
			tagTitleMapper,
			impWorld.LocDB,
			LocDB,
			config,
			provinceMapper,
			definiteFormMapper,
			imperatorRegionMapper,
			impWorld.CoaMapper,
			countyLevelGovernorships
		);

		// Give counties to rulers and governors.
		OverwriteCountiesHistory(impWorld.Countries, impWorld.JobsDB.Governorships, countyLevelCountries, countyLevelGovernorships, impWorld.Characters, impWorld.Provinces, CorrectedDate);
		ImportImperatorHoldingsIfNotDisabledByConfiguration(impWorld, config);

		LandedTitles.ImportDevelopmentFromImperator(Provinces, CorrectedDate, config.ImperatorCivilizationWorth);

		// Apply region-specific tweaks.
		HandleIcelandAndFaroeIslands(impWorld, config);

		// Apply religion-specific tweaks.
		RemoveIslamFromMapIfNotInImperator(impWorld, config);
		HandleChristianity(impWorld, config);
		HandleManichaeism(impWorld, config);

		// Now that Islam has been handled, we can generate filler holders without the risk of making them Muslim.
		GenerateFillerHoldersForUnownedLands(impWorld.Provinces, Cultures, config);
		// The filler holders have overwritten some counties, so now we can remove holders from titles that have become landless.
		LandedTitles.RemoveInvalidLandlessTitles(config.CK3BookmarkDate);
		Logger.IncrementProgress();
		if (!config.StaticDeJure) {
			LandedTitles.SetDeJureKingdomsAndAbove(config.CK3BookmarkDate, Cultures, Characters, MapData, CK3RegionMapper, LocDB, provinceMapper);
		}

		Dynasties.SetCoasForRulingDynasties(LandedTitles, config.CK3BookmarkDate);

		Characters.RemoveEmployerIdFromLandedCharacters(LandedTitles, CorrectedDate);
		Characters.PurgeUnneededCharacters(LandedTitles, Dynasties, DynastyHouses, config.CK3BookmarkDate);
		// We could convert Imperator character DNA while importing the characters.
		// But that'd be wasteful, because some of them are purged. So, we do it now.
		Characters.ConvertImperatorCharacterDNA(dnaFactory);

		// If there's a gap between the Imperator save date and the CK3 bookmark date,
		// generate successors for old I:R characters instead of making them live for centuries.
		if (config.CK3BookmarkDate.DiffInYears(impWorld.EndDate) > 1) {
			Characters.GenerateSuccessorsForOldCharacters(LandedTitles, Cultures, impWorld.EndDate, config.CK3BookmarkDate, impWorld.RandomSeed);
		}

		// Gold needs to be distributed after characters' successors are generated.
		Characters.DistributeCountriesGold(LandedTitles, config);
		Characters.ImportLegions(LandedTitles, impWorld.Units, impWorld.Characters, impWorld.Countries, config.CK3BookmarkDate, unitTypeMapper, MenAtArmsTypes, provinceMapper, LocDB, config);

		// For titles linked to I:R countries with chinese_empire government, ensure the character variables
		// needed for Dynastic Cycle script are calculated and stores as character variables.
		Characters.CalculateChineseDynasticCycleVariables(LandedTitles, impWorld.EndDate, config.CK3BookmarkDate);

		// Mark rulers of countries converted from Imperial Cult governments so the game start script
		// can set them up as temporal Heads of Faith.
		Characters.MarkImperialCultRulers(LandedTitles, config.CK3BookmarkDate);
		
		// After the purging of unneeded characters, we should clean up the title history.
		LandedTitles.CleanUpHistory(Characters, config.CK3BookmarkDate);

		// Now that the title history is basically done, convert officials as council members and courtiers.
		LandedTitles.ImportImperatorGovernmentOffices(impWorld.JobsDB.OfficeJobs, Religions, impWorld.EndDate);

		Parallel.Invoke(
			() => ImportImperatorWars(impWorld, config.CK3BookmarkDate),

			() => {
				var holySiteEffectMapper = new HolySiteEffectMapper("configurables/holy_site_effect_mappings.txt");
				Religions.DetermineHolySites(Provinces, impWorld.Religions, holySiteEffectMapper, config.CK3BookmarkDate);

				Religions.GenerateMissingReligiousHeads(LandedTitles, Characters, Provinces, Cultures, config.CK3BookmarkDate, imperatorChristianityExists);
				Logger.IncrementProgress();
			},

			() => {
				LegendSeeds.LoadSeeds(ModFS);
				LegendSeeds.RemoveAnachronisticSeeds("configurables/legend_seeds_to_remove.txt");
			},

			() => {
				Diplomacy.ImportImperatorLeagues(impWorld.DefensiveLeagues, impWorld.Countries);
			}
		);
	}

	private void ImportImperatorHoldingsIfNotDisabledByConfiguration(Imperator.World irWorld, Configuration config) {
		if (!config.SkipHoldingOwnersImport) {
			// Import holding owners as barons and counts.
			LandedTitles.ImportImperatorHoldings(Provinces, irWorld.Characters, irWorld.EndDate);
		} else {
			Logger.Info("Skipping holding owners import per configuration.");
		}
	}

	private GovernmentMapper InitializeGovernmentMapper() {
		// Load existing CK3 government IDs.
		Logger.Info("Loading CK3 government IDs...");
		var ck3GovernmentIds = new HashSet<string>();
		var governmentsParser = new Parser(implicitVariableHandling: true);
		governmentsParser.RegisterRegex(CommonRegexes.String, (reader, governmentId) => {
			ck3GovernmentIds.Add(governmentId);
			ParserHelpers.IgnoreItem(reader);
		});
		governmentsParser.ParseGameFolder("common/governments", ModFS, "txt", recursive: false, logFilePaths: true);
		Logger.IncrementProgress();

		GovernmentMapper governmentMapper = new([.. ck3GovernmentIds]);
		Logger.IncrementProgress();
		return governmentMapper;
	}

	private void RemoveIslamFromMapIfNotInImperator(Imperator.World irWorld, Configuration config) {
		// Check if any muslim religion exists in Imperator. Otherwise, remove Islam from the entire CK3 map.
		var muslimReligionExists = irWorld.AnyReligionUsedInSave(IsImperatorMuslimReligionId);
		if (muslimReligionExists) {
			Logger.Info("Found muslim religion in Imperator save, keeping Islam in CK3.");
		} else {
			RemoveIslam(config);
		}
		Logger.IncrementProgress();
	}

	internal static bool IsImperatorMuslimReligionId(string? religionId) {
		return !string.IsNullOrEmpty(religionId) && imperatorMuslimReligionIds.Contains(religionId);
	}

	internal static bool IsImperatorChristianReligionId(string? religionId) {
		return !string.IsNullOrEmpty(religionId) && imperatorChristianReligionIds.Contains(religionId);
	}

	private void HandleChristianity(Imperator.World irWorld, Configuration config) {
		var ck3BookmarkDate = config.CK3BookmarkDate;
		bool irChristianityExists = irWorld.AnyReligionUsedInSave(IsImperatorChristianReligionId);
		imperatorChristianityExists = irChristianityExists;
		if (!irChristianityExists) {
			// Vanilla title history contains Christian holders and clerical regions; clear them
			// before characters are purged so no anachronistic Christian rulers survive.
			LandedTitles.ClearHistoricalChristianTitleHistory(Religions);
		}
		if (!Religions.TryGetValue("christianity_religion", out var christianity)) {
			Logger.Debug("christianity_religion not found in religions.");
			return;
		}

		if (irChristianityExists) {
			Date nestorianSchismDate = new(432, 10, 30); // should match @after_nestorian_schism value from religion_map.txt
			Date chalcedonianSchismDate = new(451, 8, 25); // should match @after_chalcedon value from religion_map.txt
			if (ck3BookmarkDate < chalcedonianSchismDate) {
				ReplaceMiaphysiteChristianityWithNiceneChristianity(christianity, ck3BookmarkDate);
			}
			if (ck3BookmarkDate < nestorianSchismDate) {
				ReplaceNestorianChristianityWithNiceneChristianity(christianity, ck3BookmarkDate);
			}
		} else {
			RemoveChristianity(christianity, ck3BookmarkDate);
		}
	}

	private void HandleManichaeism(Imperator.World irWorld, Configuration config) {
		// Check if the manichaeism_spreads variable from the Timeline Extension from Invictus is set.
		bool irHasManichaeismSpreadVariable = irWorld.GlobalFlags.Any(f => f.Equals("manichaeism_spreads", StringComparison.OrdinalIgnoreCase));
		if (irHasManichaeismSpreadVariable) {
			Logger.Info("Found manichaeism_spreads variable set to yes in Imperator save, keeping Manichaeism in CK3.");
			return;
		}

		Logger.Info("No indication of Manichaeism spreading in Imperator save, removing Manichaeism from CK3...");
		var ck3BookmarkDate = config.CK3BookmarkDate;
		var manichaeanProvinces = GetManichaeanProvinces(Provinces, ck3BookmarkDate);

		UseNeighborProvincesToConvertProvincesOfReligion(manichaeanProvinces, ck3BookmarkDate);
		UseClosestProvincesToConvertProvincesOfReligion(manichaeanProvinces, ck3BookmarkDate);

		// Log warning if there are still Manichaean provinces left.
		if (manichaeanProvinces.Count > 0) {
			Logger.Warn($"{manichaeanProvinces.Count} Manichaean provinces left after removing Manichaeism: " +
			            $"{string.Join(", ", manichaeanProvinces.Select(p => p.Id))}");
		}
	}

	internal static HashSet<Province> GetManichaeanProvinces(IEnumerable<Province> provinces, Date date) {
		return GetProvincesOfFaithOrRite(provinces, date, manichaeanFaithOrRiteIds);
	}

	internal static HashSet<Province> GetMiaphysiteProvinces(IEnumerable<Province> provinces, Date date) {
		return GetProvincesOfFaithOrRite(provinces, date, miaphysiteFaithOrRiteIds);
	}

	internal static HashSet<Province> GetNestorianProvinces(IEnumerable<Province> provinces, Date date) {
		return GetProvincesOfFaithOrRite(provinces, date, nestorianFaithOrRiteIds);
	}

	private static HashSet<Province> GetProvincesOfFaithOrRite(
		IEnumerable<Province> provinces,
		Date date,
		IReadOnlySet<string> faithOrRiteIds
	) {
		return provinces
			.Where(province => IsProvinceOfFaithOrRite(province, date, faithOrRiteIds))
			.ToHashSet();
	}

	private static bool IsProvinceOfFaithOrRite(Province province, Date date, IReadOnlySet<string> faithOrRiteIds) {
		var faithId = province.GetFaithId(date);
		if (!string.IsNullOrEmpty(faithId) && faithOrRiteIds.Contains(faithId)) {
			return true;
		}

		var riteId = province.GetRiteId(date);
		return !string.IsNullOrEmpty(riteId) && faithOrRiteIds.Contains(riteId);
	}

	internal static HashSet<string> GetFaithAndRiteIds(Religion religion, IEnumerable<Rite> allRites) {
		var faithAndRiteIds = religion.Faiths.Select(faith => faith.Id).ToHashSet();
		foreach (var rite in allRites) {
			if (rite.FaithId is not null && faithAndRiteIds.Contains(rite.FaithId)) {
				faithAndRiteIds.Add(rite.Id);
			}
		}

		return faithAndRiteIds;
	}

	internal static string? GetPreferredChristianRiteId(Religion christianity, IEnumerable<Rite> allRites) {
		var christianRites = allRites
			.Where(rite => rite.FaithId is not null && christianity.Faiths.ContainsKey(rite.FaithId))
			.ToList();
		if (christianRites.Count == 0) {
			return null;
		}

		// Some mods may define directly named replacement rites.
		foreach (var riteId in christianReplacementRiteIds) {
			if (christianRites.Exists(rite => rite.Id == riteId)) {
				return riteId;
			}
		}

		foreach (var faithId in christianReplacementFaithIds) {
			if (!christianity.Faiths.TryGetValue(faithId, out var faith)) {
				continue;
			}

			if (faith.MainRiteId is not null && christianRites.Exists(rite => rite.Id == faith.MainRiteId)) {
				return faith.MainRiteId;
			}

			var faithRite = christianRites.Find(rite => rite.FaithId == faith.Id);
			if (faithRite is not null) {
				return faithRite.Id;
			}
		}

		return christianRites[0].Id;
	}

	private string? GetParentFaithIdForRite(string riteId) {
		return Religions.Rites.TryGetValue(riteId, out var rite) ? rite.FaithId : null;
	}

	private void ReplaceChristianProvinces(HashSet<Province> provinces, Religion christianity) {
		var replacementRiteId = GetPreferredChristianRiteId(christianity, Religions.Rites);
		if (replacementRiteId is not null) {
			var parentFaithId = GetParentFaithIdForRite(replacementRiteId);
			foreach (var province in provinces) {
				province.SetRiteIdAndOverrideExistingEntries(replacementRiteId, parentFaithId);
			}
			return;
		}

		// Fallback for installations without any Christian rites.
		var replacementFaithId = GetPreferredChristianFaithId(christianity);
		foreach (var province in provinces) {
			province.SetFaithIdAndOverrideExistingEntries(replacementFaithId);
		}
	}

	internal static string GetPreferredChristianFaithId(Religion christianity) {
		return christianReplacementFaithIds
			.Select(id => christianity.Faiths.TryGetValue(id, out var faith) ? faith : null)
			.FirstOrDefault(faith => faith is not null)?.Id ?? christianity.Faiths.First().Id;
	}

	private void DetermineCK3BookmarkDate(Imperator.World irWorld, Configuration config) {
		CorrectedDate = irWorld.EndDate.Year > 1 ? irWorld.EndDate : new Date(2, 1, 1);
		if (config.CK3BookmarkDate.Year == 0) { // bookmark date is not set
			config.CK3BookmarkDate = CorrectedDate;
			Logger.Info($"CK3 bookmark date set to: {config.CK3BookmarkDate}");
		} else if (CorrectedDate > config.CK3BookmarkDate) {
			Logger.Warn($"Corrected save can't be later than CK3 bookmark date, setting CK3 bookmark date to {CorrectedDate}!");
			config.CK3BookmarkDate = CorrectedDate;
		}
	}

	private void LoadAndDetectCK3Mods(Configuration config) {
		Logger.Info("Detecting selected CK3 mods...");
		List<Mod> incomingCK3Mods = new();
		foreach (var modPath in config.SelectedCK3Mods) {
			Logger.Info($"\tSelected CK3 mod: {modPath}");
			incomingCK3Mods.Add(new Mod(string.Empty, modPath));
		}
		Logger.IncrementProgress();

		// Let's locate, verify and potentially update those mods immediately.
		ModLoader modLoader = new();
		string? parentDir = null;
		try {
			parentDir = Directory.GetParent(config.CK3ModsPath)?.FullName;
		} catch (ArgumentException ex) {
			Logger.Warn($"Invalid CK3 mods path: {config.CK3ModsPath}: {ex.Message}");
		}
		if (parentDir is null) {
			Logger.Warn($"CK3 mods path has no parent: {config.CK3ModsPath}");
			parentDir = config.CK3ModsPath;
		}
		modLoader.LoadMods(parentDir, incomingCK3Mods, config.CK3Version, throwForOutOfDateMods: true);
		
		// Add modLoader's UsableMods to LoadedMods.
		LoadedMods.AddRange(modLoader.UsableMods);
		config.DetectSpecificCK3Mods(LoadedMods);
	}

	private void ImportImperatorWars(Imperator.World irWorld, Date ck3BookmarkDate) {
		Logger.Info("Importing I:R wars...");

		foreach (var irWar in irWorld.Wars) {
			try {
				var ck3War = new Wars.War(irWar, warMapper, provinceMapper, irWorld.Countries, irWorld.States, Provinces, LandedTitles, ck3BookmarkDate);
				if (ck3War.Attackers.Count == 0) {
					Logger.Info($"Skipping war that starts at {ck3War.StartDate}: no CK3 attackers!");
					continue;
				}
				if (ck3War.Defenders.Count == 0) {
					Logger.Info($"Skipping war that starts at {ck3War.StartDate}: no CK3 defenders!");
					continue;
				}
				if (ck3War.CasusBelli is null) {
					Logger.Info($"Skipping war that starts at {ck3War.StartDate}: no CK3 casus belli!");
					continue;
				}
				Wars.Add(ck3War);
			} catch (ConverterException e) {
				Logger.Debug($"Can't import war that starts at {irWar.StartDate}: {e.Message}");
			}
		}
		Logger.IncrementProgress();
	}

	private void LoadCorrectProvinceMappingsFile(Imperator.World irWorld, Configuration config) {
		// Terra Indomita mappings should be used if either TI or Antiquitas is detected.
		bool irHasTI = config.TerraIndomitaDetected;

		bool ck3HasRajasOfAsia = config.RajasOfAsiaEnabled;
		bool ck3HasAEP = config.AsiaExpansionProjectEnabled;
		bool ck3HasTFE = config.FallenEagleEnabled;

		string mappingsToUse;
		if (irHasTI && ck3HasRajasOfAsia) {
			mappingsToUse = "terra_indomita_to_rajas_of_asia";
		} else if (irHasTI && ck3HasAEP) {
			mappingsToUse = "terra_indomita_to_aep";
		} else if (irHasTI) {
			mappingsToUse = "terra_indomita_to_vanilla_ck3";
		} else if (config.WhenTheWorldStoppedMakingSenseEnabled) {
			mappingsToUse = "invictus_to_wtwsms";
		} else if (ck3HasTFE) {
			mappingsToUse = "invictus_to_tfe";
		} else if (config is {InvictusDetected: true, Invictus1_7Detected: true}) {
			mappingsToUse = "invictus_1_7_to_vanilla_ck3";
		} else if (config.InvictusDetected) {
			mappingsToUse = "invictus_to_vanilla_ck3";
		} else {
			mappingsToUse = "vanilla_ir_to_vanilla_ck3";
		}
		
		Logger.Info($"Using province mappings: {mappingsToUse}");
		var mappingsPath = Path.Combine("configurables/province_mappings", mappingsToUse + ".txt");
		
		provinceMapper.LoadMappings(mappingsPath);
	}

	private void LoadMenAtArmsTypes(ModFilesystem ck3ModFS, ScriptValueCollection scriptValues) {
		Logger.Info("Loading men-at-arms types...");

		const string maaPath = "common/men_at_arms_types";
		var parser = new Parser(implicitVariableHandling: true);
		parser.RegisterRegex(CommonRegexes.String, (reader, typeId) => {
			MenAtArmsTypes.AddOrReplace(new MenAtArmsType(typeId, reader, scriptValues));
		});
		parser.IgnoreAndLogUnregisteredItems();
		parser.ParseGameFolder(maaPath, ck3ModFS, "txt", true);
	}

	private void ClearFeaturedCharactersDescriptions(Date ck3BookmarkDate) {
		Logger.Info("Clearing featured characters' descriptions...");
		foreach (var title in LandedTitles) {
			if (!title.PlayerCountry) {
				continue;
			}
			var holderId = title.GetHolderId(ck3BookmarkDate);
			if (holderId != "0" && Characters.TryGetValue(holderId, out var holder)) {
				var locBlock = LocDB.GetOrCreateLocBlock($"{holder.GetName(ck3BookmarkDate)}_desc");
				locBlock.ModifyForEveryLanguage((loc, language) => string.Empty);
			}
		}
	}

	private void OverwriteCountiesHistory(CountryCollection irCountries, List<Governorship> governorships, List<KeyValuePair<Country, Dependency?>> countyLevelCountries, List<Governorship> countyLevelGovernorships, Imperator.Characters.CharacterCollection impCharacters, Imperator.Provinces.ProvinceCollection irProvinces, Date conversionDate) {
		Logger.Info("Overwriting counties' history...");
		var countyLevelCountriesByCountryId = GetFirstValuesByKey(countyLevelCountries, entry => entry.Key.Id);
		var governorshipsByCountryAndRegion = GetFirstValuesByKey(governorships, governorship => (governorship.Country.Id, governorship.Region.Id));
		FrozenSet<Governorship> countyLevelGovernorshipsSet = countyLevelGovernorships.ToFrozenSet();

		foreach (var county in LandedTitles.Counties) {
			if (county.NobleFamily == true || county.Landless == true) {
				continue;
			}
			if (county.CapitalBaronyProvinceId is null) {
				Logger.Warn($"County {county} has no capital barony province!");
				continue;
			}
			ulong capitalBaronyProvId = (ulong)county.CapitalBaronyProvinceId;
			if (capitalBaronyProvId == 0) {
				// title's capital province has an invalid ID (0 is not a valid province in CK3)
				Logger.Warn($"County {county} has invalid capital barony province!");
				continue;
			}

			if (!Provinces.ContainsKey(capitalBaronyProvId)) {
				Logger.Warn($"Capital barony province not found: {capitalBaronyProvId}");
				continue;
			}

			var ck3CapitalBaronyProvince = Provinces[capitalBaronyProvId];
			var irProvince = ck3CapitalBaronyProvince.PrimaryImperatorProvince;
			// If the county capital's primary I:R province has no owner,
			// try to use other source provinces.
			// If this fails, try using source provinces of other baronies.
			if (irProvince?.OwnerCountry is null) {
				foreach (var secondarySourceProv in ck3CapitalBaronyProvince.SecondaryImperatorProvinces) {
					if (secondarySourceProv.OwnerCountry is null) {
						continue;
					}

					irProvince = secondarySourceProv;
					Logger.Debug($"Using secondary source province {secondarySourceProv.Id} of capital barony" +
					             $"province {capitalBaronyProvId} for history of county {county.Id}!");
				}
			}
			if (irProvince?.OwnerCountry is null) {
				foreach (var barony in county.DeJureVassals) {
					var baronyCk3ProvId = barony.ProvinceId;
					if (baronyCk3ProvId is null) {
						continue;
					}
					var primarySourceProvForBarony = Provinces[baronyCk3ProvId.Value].PrimaryImperatorProvince;
					if (primarySourceProvForBarony?.OwnerCountry is null) {
						continue;
					}

					irProvince = primarySourceProvForBarony;
					Logger.Debug($"Using province {baronyCk3ProvId.Value} of barony {barony.Id} instead of" +
					             $"capital barony province {capitalBaronyProvId} for history of county {county.Id}!");
					break;
				}
			}
			if (irProvince?.OwnerCountry is null) {
				foreach (var barony in county.DeJureVassals) {
					var baronyCk3ProvId = barony.ProvinceId;
					if (baronyCk3ProvId is null) {
						continue;
					}

					var secondaryProvWithOwner = Provinces[baronyCk3ProvId.Value].SecondaryImperatorProvinces
						.FirstOrDefault(p => p.OwnerCountry is not null);
					if (secondaryProvWithOwner is null) {
						continue;
					}

					irProvince = secondaryProvWithOwner;
					Logger.Debug($"Using province {baronyCk3ProvId.Value} of barony {barony.Id} instead of" +
					             $"capital barony province {capitalBaronyProvId} for history of county {county.Id}!");
					break;
				}
			}

			if (irProvince is null) { // probably outside of Imperator map
				continue;
			}

			OverwriteCountyHistory(county, irProvince, irCountries, countyLevelCountriesByCountryId, governorshipsByCountryAndRegion, countyLevelGovernorshipsSet, impCharacters, irProvinces, conversionDate);
		}
		Logger.IncrementProgress();
	}

	internal static Dictionary<TKey, TValue> GetFirstValuesByKey<TValue, TKey>(
		IEnumerable<TValue> values,
		Func<TValue, TKey> keySelector,
		IEqualityComparer<TKey>? comparer = null
	) where TKey : notnull {
		var indexedValues = comparer is null ? new Dictionary<TKey, TValue>() : new Dictionary<TKey, TValue>(comparer);
		foreach (var value in values) {
			indexedValues.TryAdd(keySelector(value), value);
		}

		return indexedValues;
	}

	private void OverwriteCountyHistory(Title county, Imperator.Provinces.Province irProvince, CountryCollection irCountries,
		Dictionary<ulong, KeyValuePair<Country, Dependency?>> countyLevelCountriesByCountryId,
		Dictionary<(ulong CountryId, string RegionId), Governorship> governorshipsByCountryAndRegion,
		FrozenSet<Governorship> countyLevelGovernorshipsSet,
		Imperator.Characters.CharacterCollection irCharacters, Imperator.Provinces.ProvinceCollection irProvinces, Date conversionDate) {
		var irCountry = irProvince.OwnerCountry;

		if (irCountry is null || irCountry.CountryType == CountryType.rebels) { // e.g. uncolonized Imperator province
			county.SetHolder(null, conversionDate);
			county.SetDeFactoLiege(null, conversionDate);
			RevokeBaroniesFromCountyGivenToImperatorCharacter(county);
		} else {
			bool given = TryGiveCountyToCountyLevelRuler(county, irCountry, countyLevelCountriesByCountryId, irCountries);
			if (!given) {
				given = TryGiveCountyToGovernor(county, irProvince, irCountry, governorshipsByCountryAndRegion, irProvinces, countyLevelGovernorshipsSet, irCharacters);
			}
			if (!given) {
				given = TryGiveCountyToMonarch(county, irCountry);
			}
			if (!given) {
				Logger.Warn($"County {county} was not given to anyone!");
			}
		}
	}

	private bool TryGiveCountyToMonarch(Title county, Country irCountry) {
		var ck3Country = irCountry.CK3Title;
		if (ck3Country is null) {
			Logger.Warn($"{irCountry.Name} has no CK3 title!"); // should not happen
			return false;
		}

		GiveCountyToMonarch(county, ck3Country);
		RevokeBaroniesFromCountyGivenToImperatorCharacter(county);
		return true;
	}

	// Decides if governor assignment should be skipped due to capital duchy constraints.
	private static bool ShouldSkipGovernorDueToCapitalDuchy(Title county, Title ck3Country) {
		var ck3CapitalCounty = ck3Country.CapitalCounty;
		if (ck3CapitalCounty is null) {
			var logLevel = ck3Country.ImperatorCountry?.PlayerCountry == true ? Level.Warn : Level.Debug;
			Logger.Log(logLevel, $"{ck3Country} has no capital county!");
			return true;
		}
		// If title belongs to country ruler's capital's de jure duchy, it needs to be directly held by the ruler.
		var countryCapitalDuchy = ck3CapitalCounty.DeJureLiege;
		var deJureDuchyOfCounty = county.DeJureLiege;
		return countryCapitalDuchy is not null && deJureDuchyOfCounty is not null && countryCapitalDuchy.Id == deJureDuchyOfCounty.Id;
	}

	private bool TryGiveCountyToGovernor(Title county,
		Imperator.Provinces.Province irProvince,
		Country irCountry,
		Dictionary<(ulong CountryId, string RegionId), Governorship> governorshipsByCountryAndRegion,
		Imperator.Provinces.ProvinceCollection irProvinces,
		FrozenSet<Governorship> countyLevelGovernorshipsSet,
		Imperator.Characters.CharacterCollection irCharacters) {
		var ck3Country = irCountry.CK3Title;
		if (ck3Country is null) {
			Logger.Warn($"{irCountry.Name} has no CK3 title!"); // should not happen
			return false;
		}

		var parentRegionName = imperatorRegionMapper.GetParentRegionName(irProvince.Id);
		if (parentRegionName is null || !governorshipsByCountryAndRegion.TryGetValue((irCountry.Id, parentRegionName), out var governorship)) {
			// We have no matching governorship.
			return false;
		}

		if (ShouldSkipGovernorDueToCapitalDuchy(county, ck3Country)) {
			return false;
		}

		// give county to governor
		var ck3GovernorshipId = tagTitleMapper.GetTitleForGovernorship(governorship, LandedTitles, irProvinces, Provinces, imperatorRegionMapper, provinceMapper);
		if (ck3GovernorshipId is null) {
			Logger.Warn($"{nameof(ck3GovernorshipId)} is null for {ck3Country} {governorship.Region.Id}!");
			return false;
		}

		if (countyLevelGovernorshipsSet.Contains(governorship)) {
			GiveCountyToCountyLevelGovernor(county, governorship, ck3Country, irCharacters);
		} else {
			GiveCountyToGovernor(county, ck3GovernorshipId);
		}
		RevokeBaroniesFromCountyGivenToImperatorCharacter(county);
		return true;
	}

	private void GiveCountyToMonarch(Title county, Title ck3Country) {
		var date = ck3Country.GetDateOfLastHolderChange();
		var holderId = ck3Country.GetHolderId(date);

		if (Characters.TryGetValue(holderId, out var holder)) {
			county.ClearHolderSpecificHistory();
			county.SetHolder(holder, date);
		} else {
			Logger.Warn($"Holder {holderId} of county {county} doesn't exist!");
		}
		county.SetDeFactoLiege(null, date);
	}

	private void GiveCountyToGovernor(Title county, string ck3GovernorshipId) {
		var ck3Governorship = LandedTitles[ck3GovernorshipId];
		var holderChangeDate = ck3Governorship.GetDateOfLastHolderChange();
		var holderId = ck3Governorship.GetHolderId(holderChangeDate);
		if (Characters.TryGetValue(holderId, out var governor)) {
			county.ClearHolderSpecificHistory();
			county.SetHolder(governor, holderChangeDate);
		} else {
			Logger.Warn($"Holder {holderId} of county {county} doesn't exist!");
		}
		county.SetDeFactoLiege(null, holderChangeDate);
	}

	private static void GiveCountyToCountyLevelGovernor(Title county,
		Governorship governorship,
		Title ck3Country,
		Imperator.Characters.CharacterCollection impCharacters) {
		var holderChangeDate = governorship.StartDate;
		var impGovernor = impCharacters[governorship.CharacterId];
		var governor = impGovernor.CK3Character;

		county.ClearHolderSpecificHistory();
		county.SetHolder(governor, holderChangeDate);
		county.SetDeFactoLiege(ck3Country, holderChangeDate);
	}

	private bool TryGiveCountyToCountyLevelRuler(Title county,
		Country irCountry,
		Dictionary<ulong, KeyValuePair<Country, Dependency?>> countyLevelCountriesByCountryId,
		CountryCollection irCountries) {
		if (!countyLevelCountriesByCountryId.TryGetValue(irCountry.Id, out var matchingCountyLevelRuler)) {
			return false;
		}
		var dependency = matchingCountyLevelRuler.Value;

		// Give county to ruler.
		var ck3Ruler = irCountry.Monarch?.CK3Character;
		county.ClearHolderSpecificHistory();
		var ruleStartDate = irCountry.RulerTerms.OrderBy(t => t.StartDate).Last().StartDate;
		county.SetHolder(ck3Ruler, ruleStartDate);
		if (dependency is not null) {
			var irOverlord = dependency.OverlordId;
			var ck3Overlord = irCountries[irOverlord].CK3Title;
			county.SetDeFactoLiege(ck3Overlord, dependency.StartDate);
		} else {
			county.SetDeFactoLiege(null, ruleStartDate);
		}
		RevokeBaroniesFromCountyGivenToImperatorCharacter(county);
		return true;
	}

	private static void RevokeBaroniesFromCountyGivenToImperatorCharacter(Title county) {
		foreach (var barony in county.DeJureVassals) {
			// Skip the county capital barony.
			if (barony.ProvinceId == county.CapitalBaronyProvinceId) {
				continue;
			}
			
			// Clear the barony holders history.
			barony.ClearHolderSpecificHistory();
		}
	}

	private void HandleIcelandAndFaroeIslands(Imperator.World irWorld, Configuration config) {
		Logger.Info("Handling Iceland and Faroe Islands...");
		Date bookmarkDate = config.CK3BookmarkDate;
		var year = bookmarkDate.Year;
		
		OrderedSet<string> titleIdsToHandle;
		if (config.FallenEagleEnabled) {
			// Iceland doesn't exist on TFE map.
			titleIdsToHandle = ["c_faereyar"];
		} else if (config.TerraIndomitaDetected) {
			// The Faroe Islands are on the map in TI, so it should be handled normally instead of being given an Eremitic holder.
			titleIdsToHandle = ["d_iceland"];
		} else {
			titleIdsToHandle = ["d_iceland", "c_faereyar"];
		}

		bool generateHermits = true;
		IEnumerable<string> faithCandidates = new OrderedSet<string>();
		Queue<string> namePool = new();
		const string defaultCultureId = "irish";
		string cultureId = defaultCultureId;

		switch (year) {
			case <= 300:
				UsePaganRulersForIcelandAndFaroeIslands(out faithCandidates, out cultureId, out namePool);
				break;
			case < 874:
				faithCandidates = new OrderedSet<string> { "insular_celtic", "catholic", "orthodox", "chalcedonian", "nicene" };
				var christianFaiths = Religions.TryGetValue("christianity_religion", out var christianityReligion) ? christianityReligion.Faiths : [];

				// If there is at least one Irish Christian county, give it to the Irish Papar.
				// If there is at least one Christian county of another Gaelic culture, give it to a character of this Gaelic culture.
				var cultureCandidates = new[] { "irish", "gaelic" };
				bool provinceFound = false;
				foreach (var potentialCultureId in cultureCandidates) {
					var cultureProvinces = Provinces.Where(p =>
						p.GetCultureId(bookmarkDate) == potentialCultureId);
					foreach (var cultureProvince in cultureProvinces) {
						var faithId = cultureProvince.GetFaithId(bookmarkDate);
						if (faithId is null || !christianFaiths.ContainsKey(faithId)) {
							continue;
						}
						provinceFound = true;
						cultureId = potentialCultureId;
						faithCandidates = faithCandidates.Prepend(faithId);
						break;
					}
					if (provinceFound) {
						break;
					}
				}
				if (!provinceFound) {
					// If all the Gaels are pagan but at least one province in Ireland or Scotland is Christian,
					// give the handled titles to a generated ruler of the same culture as that Christian province.
					var potentialSourceProvinces = Provinces.Where(p =>
						CK3RegionMapper.ProvinceIsInRegion(p.Id, "custom_ireland") || CK3RegionMapper.ProvinceIsInRegion(p.Id, "custom_scotland"));
					foreach (var potentialSourceProvince in potentialSourceProvinces) {
						var faithId = potentialSourceProvince.GetFaithId(bookmarkDate);
						if (faithId is null || !christianFaiths.ContainsKey(faithId)) {
							continue;
						}
						provinceFound = true;
						cultureId = potentialSourceProvince.GetCultureId(bookmarkDate) ?? defaultCultureId;
						faithCandidates = faithCandidates.Prepend(faithId);
						break;
					}
				}
				if (!provinceFound) {
					// Give up and create a pagan ruler.
					UsePaganRulersForIcelandAndFaroeIslands(out faithCandidates, out cultureId, out namePool);
				} else {
					Logger.Info("Giving Iceland and Faroe Islands to Papar...");
					namePool = new Queue<string>(["Canann", "Petair", "Fergus"]);
				}
				break;
			default:
				Logger.Info("Keeping Iceland and Faroe Islands as is in history...");
				// Let CK3 use rulers from its history.
				generateHermits = false;
				break;
		}

		if (generateHermits) {
			var faithId = faithCandidates.First(candidate => Religions.GetFaith(candidate) is not null);
			foreach (var titleId in titleIdsToHandle) {
				if (!LandedTitles.TryGetValue(titleId, out var title)) {
					Logger.Warn($"Title {titleId} not found!");
					continue;
				}

				GenerateHermitForTitle(title, namePool, bookmarkDate, faithId, cultureId, config);
			}
		}

		Logger.IncrementProgress();
	}

	private void UsePaganRulersForIcelandAndFaroeIslands(out IEnumerable<string> faithCandidates, out string cultureId, out Queue<string> namePool) {
		Logger.Info("Giving Iceland and Faroe Islands to pagan Gaels...");
		faithCandidates = new OrderedSet<string> { "gaelic_paganism", "celtic_pagan", "briton_paganism", "pagan" };
		cultureId = "gaelic";
		// ReSharper disable once StringLiteralTypo
		namePool = new Queue<string>(["A_engus", "Domnall", "Rechtabra"]);
	}

	private void GenerateHermitForTitle(Title title, Queue<string> namePool, Date bookmarkDate, string faithId, string cultureId, Configuration config) {
		Logger.Debug($"Generating hermit for {title.Id}...");

		var hermit = new Character($"IRToCK3_{title.Id}_hermit", namePool.Dequeue(), bookmarkDate.ChangeByYears(-50), Characters);
		hermit.SetFaithId(faithId, date: null);
		hermit.SetCultureId(cultureId, date: null);
		hermit.History.AddFieldValue(date: null, "traits", "trait", "chaste");
		hermit.History.AddFieldValue(date: null, "traits", "trait", "celibate");
		hermit.History.AddFieldValue(date: null, "traits", "trait", "devoted");
		var eremiteEffect = new StringOfItem("{ set_variable = IRToCK3_eremite_flag }");
		hermit.History.AddFieldValue(config.CK3BookmarkDate, "effects", "effect", eremiteEffect);
		Characters.AddOrReplace(hermit);

		title.SetHolder(hermit, bookmarkDate);
		title.SetGovernment("eremitic_government", bookmarkDate);

		OrderedSet<Title> countiesToHandle = [..title.GetDeJureVassalsAndBelow(rankFilter: "c").Values];
		if (title.Rank == TitleRank.county) {
			countiesToHandle.Add(title);
		}
		foreach (var county in countiesToHandle) {
			county.SetHolder(hermit, bookmarkDate);
			county.SetDevelopmentLevel(0, bookmarkDate);
			foreach (var provinceId in county.CountyProvinceIds) {
				if (!Provinces.TryGetValue(provinceId, out var province)) {
					Logger.Warn($"Province {provinceId} not found for county {county.Id}!");
					continue;
				}
				
				province.History.RemoveHistoryPastDate("1.1.1");
				province.SetFaithId(faithId, date: null);
				province.SetCultureId(cultureId, date: null);
				province.SetBuildings(new List<string>(), date: null);
				province.History.Fields["holding"].RemoveAllEntries();
			}
		}
	}

	/// <summary>
	/// It makes no sense to have Islam on the map before the rise of Islam.
	/// This method removes it.
	/// </summary>
	private void RemoveIslam(Configuration config) {
		Logger.Info("Removing Islam from the map...");
		var date = config.CK3BookmarkDate;

		if (!Religions.TryGetValue("islam_religion", out var islam)) {
			Logger.Debug("islam_religion not found in religions.");
			return;
		}

		var muslimFaiths = islam.Faiths;
		var muslimFaithOrRiteIds = GetFaithAndRiteIds(islam, Religions.Rites);
		var muslimProvinces = GetProvincesOfFaithOrRite(Provinces, date, muslimFaithOrRiteIds);

		var regionToNewFaithMap = new List<KeyValuePair<string, string>> {
			// Africa
			new("world_africa_north", "berber_pagan"),
			new("world_africa_west", "berber_pagan"),
			new("world_africa_east", "waaqism_pagan"),
			new("world_africa_sahara", "berber_pagan"),
			new("world_africa", "berber_pagan"),
			// Rest of the world
			new("world_middle_east", "arabic_pagan"),
		}.Where(kvp => Religions.GetFaith(kvp.Value) is not null);

		foreach (var province in muslimProvinces.ToArray()) {
			foreach (var (regionId, faithId) in regionToNewFaithMap) {
				if (!CK3RegionMapper.ProvinceIsInRegion(province.Id, regionId)) {
					continue;
				}

				province.SetFaithIdAndOverrideExistingEntries(faithId);
				muslimProvinces.Remove(province);
				break;
			}
		}
		
		UseNeighborProvincesToConvertProvincesOfReligion(muslimProvinces, date);
		UseClosestProvincesToConvertProvincesOfReligion(muslimProvinces, date);
		UseFallbackNonMuslimFaithToRemoveIslam(muslimProvinces, muslimFaiths);

		// Log warning if there are still muslim provinces left.
		if (muslimProvinces.Count > 0) {
			Logger.Warn($"{muslimProvinces.Count} muslim provinces left after removing Islam: " +
			            $"{string.Join(", ", muslimProvinces.Select(p => p.Id))}");
		}
	}

	private void UseFallbackNonMuslimFaithToRemoveIslam(HashSet<Province> muslimProvinces, IdObjectCollection<string, Faith> muslimFaiths) {
		if (muslimProvinces.Count == 0) {
			return;
		}

		var fallbackFaith = Religions.Faiths.FirstOrDefault(f => !muslimFaiths.ContainsKey(f.Id));
		if (fallbackFaith is not null) {
			foreach (var province in muslimProvinces.ToArray()) {
				Logger.Debug($"Using fallback faith \"{fallbackFaith.Id}\" for province {province.Id}");
				province.SetFaithIdAndOverrideExistingEntries(fallbackFaith.Id);
				muslimProvinces.Remove(province);
			}
		}
	}

	private void UseClosestProvincesToConvertProvincesOfReligion(HashSet<Province> provincesOfReligion, Date date) {
		if (provincesOfReligion.Count == 0) {
			return;
		}

		var (candidateProvinces, candidateXs, candidateYs) = BuildClosestReligionCandidates(provincesOfReligion, date);
		foreach (var province in provincesOfReligion.ToArray()) {
			if (TryUseClosestReligion(province, candidateProvinces, candidateXs, candidateYs, date)) {
				provincesOfReligion.Remove(province);
			}
		}
	}

	private (List<Province> Provinces, List<double> Xs, List<double> Ys) BuildClosestReligionCandidates(
		HashSet<Province> provincesOfReligion,
		Date date
	) {
		var provincePositions = MapData.ProvincePositions;

		// Resolve candidate positions once into parallel arrays to avoid
		// per-pair dictionary lookups inside the distance loop (O(remaining x candidates)).
		var candidateProvinces = new List<Province>();
		var candidateXs = new List<double>();
		var candidateYs = new List<double>();
		foreach (var candidate in Provinces) {
			if (provincesOfReligion.Contains(candidate)) {
				continue;
			}
			if (candidate.GetFaithId(date) is null && candidate.GetRiteId(date) is null) {
				continue;
			}
			if (MapData.IsImpassable(candidate.Id)) {
				continue;
			}
			if (!provincePositions.TryGetValue(candidate.Id, out var candidatePosition)) {
				Logger.Warn($"Province {candidate.Id} has no position defined!");
				continue;
			}

			candidateProvinces.Add(candidate);
			candidateXs.Add(candidatePosition.X);
			candidateYs.Add(candidatePosition.Y);
		}

		return (candidateProvinces, candidateXs, candidateYs);
	}

	private bool TryUseClosestReligion(
		Province province,
		IReadOnlyList<Province> candidateProvinces,
		IReadOnlyList<double> candidateXs,
		IReadOnlyList<double> candidateYs,
		Date date
	) {
		if (!MapData.ProvincePositions.TryGetValue(province.Id, out var provincePosition)) {
			Logger.Warn($"Province {province.Id} has no position defined!");
			return false;
		}

		Province? closestValidProvince = null;
		double shortestDistanceSquared = double.MaxValue;
		for (var i = 0; i < candidateProvinces.Count; ++i) {
			var xDiff = provincePosition.X - candidateXs[i];
			var yDiff = provincePosition.Y - candidateYs[i];
			var distanceSquared = (xDiff * xDiff) + (yDiff * yDiff);
			if (distanceSquared == 0 || distanceSquared >= shortestDistanceSquared) {
				continue;
			}

			shortestDistanceSquared = distanceSquared;
			closestValidProvince = candidateProvinces[i];
		}
		if (closestValidProvince is null) {
			return false;
		}

		var riteId = closestValidProvince.GetRiteId(date);
		if (riteId is not null) {
			var faithId = GetParentFaithIdForRite(riteId);
			Logger.Debug($"Using rite \"{riteId}\" of closest province for province {province.Id}");
			province.SetRiteIdAndOverrideExistingEntries(riteId, faithId);
		} else {
			var faithId = closestValidProvince.GetFaithId(date)!;
			Logger.Debug($"Using faith \"{faithId}\" of closest province for province {province.Id}");
			province.SetFaithIdAndOverrideExistingEntries(faithId);
		}

		return true;
	}

	private void UseNeighborProvincesToConvertProvincesOfReligion(HashSet<Province> provincesOfReligion, Date date) {
		foreach (var province in provincesOfReligion.ToArray()) {
			if (TryUseNeighborReligion(province, provincesOfReligion, date)) {
				provincesOfReligion.Remove(province);
			}
		}
	}

	private bool TryUseNeighborReligion(Province province, HashSet<Province> provincesOfReligion, Date date) {
		var neighborIds = MapData.GetNeighborProvinceIds(province.Id);
		if (neighborIds.Count == 0) {
			return false;
		}

		string? neighborFaithId = null;
		string? neighborRiteId = null;
		foreach (var neighborId in neighborIds) {
			if (!Provinces.TryGetValue(neighborId, out var neighborProvince)) {
				continue;
			}

			if (provincesOfReligion.Contains(neighborProvince)) {
				continue;
			}

			neighborFaithId = neighborProvince.GetFaithId(date);
			neighborRiteId = neighborProvince.GetRiteId(date);
			if (neighborFaithId is not null || neighborRiteId is not null) {
				break;
			}
		}

		if (neighborRiteId is not null) {
			var faithId = GetParentFaithIdForRite(neighborRiteId);
			Logger.Debug($"Using neighbor's rite \"{neighborRiteId}\" for province {province.Id}.");
			province.SetRiteIdAndOverrideExistingEntries(neighborRiteId, faithId);
			return true;
		}

		if (neighborFaithId is not null) {
			Logger.Debug($"Using neighbor's faith \"{neighborFaithId}\" for province {province.Id}.");
			province.SetFaithIdAndOverrideExistingEntries(neighborFaithId);
			return true;
		}

		return false;
	}
	private void RemoveChristianity(Religion christianity, Date ck3BookmarkDate) {
		Logger.Info("Removing Christianity from the map...");

		var christianFaithOrRiteIds = GetFaithAndRiteIds(christianity, Religions.Rites);
		var christianProvinces = GetProvincesOfFaithOrRite(Provinces, ck3BookmarkDate, christianFaithOrRiteIds);

		UseNeighborProvincesToConvertProvincesOfReligion(christianProvinces, ck3BookmarkDate);
		UseClosestProvincesToConvertProvincesOfReligion(christianProvinces, ck3BookmarkDate);

		// Log warning if there are still Christian provinces left.
		if (christianProvinces.Count > 0) {
			Logger.Warn($"{christianProvinces.Count} Christian provinces left after removing Christianity: " +
			            $"{string.Join(", ", christianProvinces.Select(p => p.Id))}");
		}
	}

	private void ReplaceMiaphysiteChristianityWithNiceneChristianity(Religion christianity, Date ck3BookmarkDate) {
		Logger.Info("Replacing Miaphysite Christianity with Nicene Christianity...");

		var miaphysiteProvinces = GetMiaphysiteProvinces(Provinces, ck3BookmarkDate);
		ReplaceChristianProvinces(miaphysiteProvinces, christianity);
	}

	private void ReplaceNestorianChristianityWithNiceneChristianity(Religion christianity, Date ck3BookmarkDate) {
		Logger.Info("Replacing Nestorian Christianity with Nicene Christianity...");

		var nestorianProvinces = GetNestorianProvinces(Provinces, ck3BookmarkDate);
		ReplaceChristianProvinces(nestorianProvinces, christianity);
	}

	private void GenerateFillerHoldersForUnownedLands(Imperator.Provinces.ProvinceCollection irProvinces, CultureCollection cultures, Configuration config) {
		Logger.Info("Generating filler holders for unowned lands...");
		var date = config.CK3BookmarkDate;
		List<Title> unheldCounties = [];
		foreach (var county in LandedTitles.Counties) {
			if (county.NobleFamily == true || county.Landless == true) {
				continue;
			}

			// If the county's provinces are have no owners in Imperator,
			// // generate a filler holder even if a valid vanilla holder exists.
			// This fixes stuff like a vanilla Tang China in one county.
			if (CountyMapsOnlyToUnownedImperatorProvinces(county, irProvinces)) {
				Logger.Debug($"Adding {county.Id} to unheld counties because all its provinces are mapped to I:R wastelands.");
				unheldCounties.Add(county);
				continue;
			}

			var holderId = county.GetHolderId(date);
			if (holderId == "0") {
				unheldCounties.Add(county);
			} else if (Characters.TryGetValue(holderId, out var holder)) {
				if (holder.DeathDate is not null && holder.DeathDate <= date) {
					Logger.Debug($"Adding {county.Id} to unheld counties because holder {holderId} is dead.");
					unheldCounties.Add(county);
				}
			}
		}

		var duchyIdToHolderDict = new Dictionary<string, Character>();

		foreach (var county in unheldCounties) {
			if (config.FillerDukes) {
				var duchy = county.DeJureLiege;
				if (duchy is not null && duchy.Rank == TitleRank.duchy) {
					if (duchyIdToHolderDict.TryGetValue(duchy.Id, out var duchyHolder)) {
						county.SetHolder(duchyHolder, date);
						continue;
					}
				}
			}

			var candidateProvinces = new OrderedSet<Province>();
			if (county.CapitalBaronyProvinceId is not null) {
				// Give priority to capital province.
				if (Provinces.TryGetValue(county.CapitalBaronyProvinceId.Value, out var capitalProvince)) {
					candidateProvinces.Add(capitalProvince);
				}
			}

			foreach (var provinceId in county.CountyProvinceIds) {
				if (Provinces.TryGetValue(provinceId, out var province)) {
					candidateProvinces.Add(province);
				}
			}

			int pseudoRandomSeed;
			if (candidateProvinces.Count != 0) {
				pseudoRandomSeed = (int)candidateProvinces.First().Id;
			} else {
				// Use county ID for seed if no province is available.
				pseudoRandomSeed = county.Id.Aggregate(0, (current, c) => current + c);
			}
			
			var culture = FindCultureForGeneratedHolder(candidateProvinces, county, date, cultures);
			var faithId = FindFaithIdForGeneratedHolder(candidateProvinces, county, date);

			var name = GetGeneratedHolderName(culture, pseudoRandomSeed, out var female);
			int age = 18 + (pseudoRandomSeed % 60);
			var holder = new Character($"IRToCK3_{county.Id}_holder", name, date, Characters) {
				FromImperator = true,
				Female = female,
				BirthDate = date.ChangeByYears(-age)
			};
			holder.SetFaithId(faithId, null);
			holder.SetCultureId(culture.Id, null);
			holder.History.AddFieldValue(holder.BirthDate, "effects", "effect", "{ set_variable = irtock3_uncolonized_filler }");
			Characters.AddOrReplace(holder);

			string government = CountyHasCastleHolding(county, date)
				? "feudal_government"
				: "tribal_government";

			county.SetHolder(holder, date);
			if (config.FillerDukes) {
				var duchy = county.DeJureLiege;
				if (duchy is null || duchy.Rank != TitleRank.duchy) {
					continue;
				}

				duchy.SetHolder(holder, date);
				duchy.SetGovernment(government, date);
				duchy.SetDeFactoLiege(newLiege: null, date);
				duchyIdToHolderDict[duchy.Id] = holder;
			} else {
				county.SetGovernment(government, date);
			}
			county.SetDeFactoLiege(newLiege: null, date);
		}
	}

	private bool CountyMapsOnlyToUnownedImperatorProvinces(Title county, Imperator.Provinces.ProvinceCollection irProvinces) {
		bool hasMappedProvince = false;
		foreach (var countyProvinceId in county.CountyProvinceIds) {
			foreach (var imperatorProvinceId in provinceMapper.GetImperatorProvinceNumbers(countyProvinceId)) {
				hasMappedProvince = true;
				if (irProvinces.TryGetValue(imperatorProvinceId, out var irProvince) && irProvince.OwnerCountry is not null) {
					return false;
				}
			}
		}

		return hasMappedProvince;
	}

	private Culture FindCultureForGeneratedHolder(OrderedSet<Province> candidateProvinces, Title county, Date date, CultureCollection cultures) {
		var culture = FindFirstProvinceValue(candidateProvinces, province => province.GetCulture(date, cultures));
		if (culture is not null) {
			return culture;
		}

		Logger.Debug($"Trying to use de jure duchy for culture of holder for {county.Id}...");
		var deJureDuchy = county.DeJureLiege;
		if (deJureDuchy is not null) {
			culture = FindFirstProvinceValueInDuchy(deJureDuchy, province => province.GetCulture(date, cultures));
			if (culture is not null) {
				return culture;
			}
		}

		var deJureKingdom = deJureDuchy?.DeJureLiege;
		if (deJureKingdom is not null) {
			Logger.Debug($"Trying to use de jure kingdom for culture of holder for {county.Id}...");
			culture = FindFirstProvinceValueInKingdom(deJureKingdom, province => province.GetCulture(date, cultures));
			if (culture is not null) {
				return culture;
			}
		}

		Logger.Warn($"Found no fitting culture for generated holder of {county.Id}, using first culture from database!");
		return cultures.First();
	}

	private string FindFaithIdForGeneratedHolder(OrderedSet<Province> candidateProvinces, Title county, Date date) {
		var faithId = FindFirstProvinceValue(candidateProvinces, province => province.GetFaithId(date));
		if (faithId is not null) {
			return faithId;
		}

		Logger.Debug($"Trying to use de jure duchy for faith of holder for {county.Id}...");
		var deJureDuchy = county.DeJureLiege;
		if (deJureDuchy is not null) {
			faithId = FindFirstProvinceValueInDuchy(deJureDuchy, province => province.GetFaithId(date));
			if (faithId is not null) {
				return faithId;
			}
		}

		var deJureKingdom = deJureDuchy?.DeJureLiege;
		if (deJureKingdom is not null) {
			Logger.Debug($"Trying to use de jure kingdom for faith of holder for {county.Id}...");
			faithId = FindFirstProvinceValueInKingdom(deJureKingdom, province => province.GetFaithId(date));
			if (faithId is not null) {
				return faithId;
			}
		}

		Logger.Warn($"Found no fitting faith for generated holder of {county.Id}, using first faith from database!");
		return Religions.Faiths.First().Id;
	}

	private static T? FindFirstProvinceValue<T>(IEnumerable<Province> provinces, Func<Province, T?> selector) where T : class {
		foreach (var province in provinces) {
			var value = selector(province);
			if (value is not null) {
				return value;
			}
		}

		return null;
	}

	private T? FindFirstProvinceValueInDuchy<T>(Title duchy, Func<Province, T?> selector) where T : class {
		foreach (var province in Provinces) {
			if (!duchy.DuchyContainsProvince(province.Id)) {
				continue;
			}

			var value = selector(province);
			if (value is not null) {
				return value;
			}
		}

		return null;
	}

	private T? FindFirstProvinceValueInKingdom<T>(Title kingdom, Func<Province, T?> selector) where T : class {
		foreach (var province in Provinces) {
			if (!kingdom.KingdomContainsProvince(province.Id)) {
				continue;
			}

			var value = selector(province);
			if (value is not null) {
				return value;
			}
		}

		return null;
	}

	private static string GetGeneratedHolderName(Culture culture, int pseudoRandomSeed, out bool female) {
		var maleName = GetNameFromNameLists(culture.NameLists, pseudoRandomSeed, useFemaleNames: false);
		if (maleName is not null) {
			female = false;
			return maleName;
		}

		female = true;
		return GetNameFromNameLists(culture.NameLists, pseudoRandomSeed, useFemaleNames: true)!;
	}

	private static string? GetNameFromNameLists(IReadOnlyCollection<NameList> nameLists, int pseudoRandomSeed, bool useFemaleNames) {
		int totalNameCount = 0;
		foreach (var nameList in nameLists) {
			totalNameCount += useFemaleNames ? nameList.FemaleNames.Count : nameList.MaleNames.Count;
		}

		if (totalNameCount == 0) {
			return null;
		}

		var remainingIndex = pseudoRandomSeed % totalNameCount;
		foreach (var nameList in nameLists) {
			var names = useFemaleNames ? nameList.FemaleNames : nameList.MaleNames;
			if (remainingIndex < names.Count) {
				return names.ElementAt(remainingIndex);
			}

			remainingIndex -= names.Count;
		}

		return null;
	}

	private bool CountyHasCastleHolding(Title county, Date date) {
		foreach (var provinceId in county.CountyProvinceIds) {
			if (!Provinces.TryGetValue(provinceId, out var province)) {
				continue;
			}

			if (province.GetHoldingType(date) == "castle_holding") {
				return true;
			}
		}

		return false;
	}

	private void DetermineCK3Dlcs(Configuration config) {
		var dlcFolderPath = Path.Join(config.CK3Path, "game/dlc");
		if (!Directory.Exists(dlcFolderPath)) {
			Logger.Warn($"CK3 DLC folder not found: {dlcFolderPath}");
			return;
		}

		System.Collections.Generic.OrderedDictionary<string, string> dlcFileToDlcFlagDict = new() {
			{"dlc001.dlc", "garments_of_hre"},
			{"dlc002.dlc", "fashion_of_abbasid_court"},
			{"dlc003.dlc", "northern_lords"},
			{"dlc004.dlc", "royal_court"},
			{"dlc005.dlc", "fate_of_iberia"},
			{"dlc006.dlc", "friends_and_foes"},
			{"dlc007.dlc", "tours_and_tournaments"},
			{"dlc008.dlc", "elegance_of_empire"},
			{"dlc009.dlc", "wards_and_wardens"},
			{"dlc010.dlc", "legacy_of_persia"},
			{"dlc011.dlc", "legends_of_the_dead"},
			{"dlc012.dlc", "north_african_attire"},
			{"dlc013.dlc", "couture_of_capets"},
			{"dlc014.dlc", "roads_to_power"},
			{"dlc015.dlc", "wandering_nobles"},
			{"dlc016.dlc", "west_slavic_attire"},
			{"dlc017.dlc", "medieval_monuments"},
			{"dlc018.dlc", "arctic_attire"},
			{"dlc019.dlc", "crowns_of_the_world"},
			{"dlc020.dlc", "khans_of_the_steppe"},
			{"dlc021.dlc", "coronations"},
			{"dlc022.dlc", "all_under_heaven"},
			{"dlc023.dlc", "high_medieval_warfare_attire"},
			{"dlc024.dlc", "holy_buildings"},
			{"dlc025.dlc", "north_pacific_attire"},
			{"dlc026.dlc", "east_asian_wonders"},
			{"dlc027.dlc", "celestial_court_attire"},
			{"dlc028.dlc", "symbols_of_authority"},
			{"dlc029.dlc", "songs_of_the_realm"},
			{"dlc030.dlc", "by_god_alone"},
			{"dlc031.dlc", "silk_and_silver"},
		};
		
		var dlcFiles = Directory.GetFiles(dlcFolderPath, "*.dlc", SearchOption.AllDirectories);
		foreach (var dlcFile in dlcFiles) {
			var dlcFileName = Path.GetFileName(dlcFile);
			if (dlcFileToDlcFlagDict.TryGetValue(dlcFileName, out var dlcFlag)) {
				Logger.Info($"Found DLC: {dlcFlag}");
				enabledDlcFlags.Add(dlcFlag);
			} else {
				Logger.Warn($"Unknown DLC file: {dlcFileName}");
			}
		}
	}

	private static readonly HashSet<string> manichaeanFaithOrRiteIds = ["manichaean_faith", "manichean", "mingism"];
	private static readonly HashSet<string> miaphysiteFaithOrRiteIds = ["miaphysitism", "miaphysite", "coptic", "coptic_rite", "antiochian_rite", "ethiopian_rite", "armenian_apostolic", "armenian_rite"];
	private static readonly HashSet<string> nestorianFaithOrRiteIds = ["nestorian", "indian_catholic"];
	// christian_faith is the vanilla Chalcedonian faith; nicene/chalcedonian come from TFE and are preferred when available.
	private static readonly string[] christianReplacementFaithIds = ["nicene", "chalcedonian", "christian_faith", "orthodox", "catholic"];
	private static readonly string[] christianReplacementRiteIds = ["nicene", "chalcedonian"];

	// Imperator religion IDs that represent Christianity. A save may use only one of these instead of
	// the generic "christianity" religion, so all of them must be recognized before Christianity is removed.
	private static readonly HashSet<string> imperatorChristianReligionIds = new(StringComparer.OrdinalIgnoreCase) {
		"christianity", "christian", "catholic", "orthodox", "apostolic", "arian", "arianist",
		"coptic", "nestorian", "insular", "iconoclast",
	};

	// Imperator religion IDs that represent Islam. Keep in sync with the Islamic religions in religion_map.txt.
	private static readonly HashSet<string> imperatorMuslimReligionIds = new(StringComparer.OrdinalIgnoreCase) {
		"muslim", "islam", "ashari", "maturidi", "sunni", "shiite", "ismaili", "ibadi", "kharijite", "azariqa",
	};
	private readonly DeathReasonMapper deathReasonMapper = new();
	private readonly DefiniteFormMapper definiteFormMapper = new(Path.Combine("configurables", "definite_form_names.txt"));
	private readonly NicknameMapper nicknameMapper = new(Path.Combine("configurables", "nickname_map.txt"));
	private readonly ProvinceMapper provinceMapper = new();
	private readonly TagTitleMapper tagTitleMapper = new(
		tagTitleMappingsPath: Path.Combine("configurables", "title_map.txt"),
		governorshipTitleMappingsPath: Path.Combine("configurables", "governorMappings.txt"),
		rankMappingsPath: "configurables/country_rank_map.txt"
	);
	private readonly UnitTypeMapper unitTypeMapper = new("configurables/unit_types_map.txt");
	private readonly ImperatorRegionMapper imperatorRegionMapper;
	private readonly WarMapper warMapper = new("configurables/wargoal_mappings.txt");
}

