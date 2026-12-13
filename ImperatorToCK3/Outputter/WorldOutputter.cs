using commonItems;
using commonItems.Collections;
using commonItems.Exceptions;
using commonItems.Mods;
using commonItems.Serialization;
using DotLiquid;
using ImperatorToCK3.CK3;
using ImperatorToCK3.CK3.Dynasties;
using ImperatorToCK3.CK3.Legends;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.CommonUtils;
using ImperatorToCK3.Mappers.CoA;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ImperatorToCK3.Outputter;

internal static class WorldOutputter {
	private const string blankModCoaDefinitionsPath = "blankMod/output/common/coat_of_arms/coat_of_arms";

	/// <summary>
	/// Collects the emblem file names referenced by every CoA in the output mod: the generated ones
	/// (titles and dynasties) and the ones that ship with the mod.
	/// </summary>
	/// <returns>
	/// The referenced names, or null to copy every emblem. Null is returned when no referenced emblem
	/// is found at all, which means the mod's own CoA definitions could not be read; copying every
	/// emblem is wasteful, but dropping all of them would break every coat of arms.
	/// </returns>
	internal static FrozenSet<string>? CollectReferencedEmblemFileNames(
		Title.LandedTitles titles,
		DynastyCollection dynasties,
		CoaMapper ck3CoaMapper,
		string shippedCoaDefinitionsFolder = blankModCoaDefinitionsPath
	) {
		var coaDefinitions = CoatOfArmsOutputter.GetOutputCoaDefinitions(titles, dynasties, ck3CoaMapper)
			.Select(coa => coa.Definition);
		var shippedCoaDefinitions = CoatOfArmsEmblemsOutputter.ReadCoaDefinitionFiles(shippedCoaDefinitionsFolder);
		var referencedEmblemFileNames = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames(coaDefinitions.Concat(shippedCoaDefinitions));

		if (referencedEmblemFileNames.Count == 0) {
			Logger.Warn($"Found no emblems referenced by the coats of arms in {shippedCoaDefinitionsFolder}! Copying all emblems.");
			return null;
		}

		return referencedEmblemFileNames;
	}

	public static void OutputWorld(World ck3World, Imperator.World imperatorWorld, Configuration config) {
		var outputName = config.OutputModName;
		var outputPath = Path.Combine("output", config.OutputModName);
		
		// The output mod folder has already been prepared while processing the CK3 world.

		OutputModFile(outputName);

		CreateFolders(outputPath);

		// Only the emblems referenced by the output mod's CoAs are converted or copied.
		var referencedEmblemFileNames = CollectReferencedEmblemFileNames(ck3World.LandedTitles, ck3World.Dynasties, ck3World.CK3CoaMapper);

		Task.WaitAll(
			GeographicalRegionOutputter.OutputRegions(outputPath, ck3World.CK3RegionMapper),
			CharactersOutputter.OutputEverything(outputPath, ck3World.Characters, imperatorWorld.EndDate, config.CK3BookmarkDate, ck3World.ModFS),
			DynastiesOutputter.OutputDynastiesAndHouses(outputPath, ck3World.Dynasties, ck3World.DynastyHouses),

			ProvincesOutputter.OutputProvinces(outputPath, ck3World.Provinces, ck3World.LandedTitles),
			TitlesOutputter.OutputTitles(outputPath, ck3World.LandedTitles),

			PillarOutputter.OutputPillars(outputPath, ck3World.CulturalPillars),
			CulturesOutputter.OutputCultures(outputPath, ck3World.Cultures, ck3World.ModFS, config, ck3World.CorrectedDate),

			ReligionsOutputter.OutputReligionsAndHolySites(outputPath, ck3World.Religions, ck3World.LocDB),

			WarsOutputter.OutputWars(outputPath, ck3World.Wars),

			SuccessionTriggersOutputter.OutputSuccessionTriggers(outputPath, ck3World.LandedTitles, config.CK3BookmarkDate),

			OnActionOutputter.OutputEverything(config, ck3World.ModFS, outputPath),

			WriteDummyStruggleHistory(outputPath),
			OutputLegendSeeds(outputPath, ck3World.LegendSeeds),

			NamedColorsOutputter.OutputNamedColors(outputPath, imperatorWorld.NamedColors, ck3World.NamedColors),

			CoatOfArmsEmblemsOutputter.CopyEmblems(outputPath, imperatorWorld.ModFS, referencedEmblemFileNames),
			CoatOfArmsOutputter.OutputCoas(outputPath, ck3World.LandedTitles, ck3World.Dynasties, ck3World.CK3CoaMapper),
			Task.Run(() => CoatOfArmsOutputter.CopyCoaPatterns(imperatorWorld.ModFS, outputPath)),

			BookmarkOutputter.OutputBookmark(ck3World, config, ck3World.LocDB)
		);

		Task.WaitAll(
			DecisionsOutputter.TweakERERestorationDecision(ck3World.LandedTitles, ck3World.ModFS, outputPath),

			Task.Run(() => {
				if (config.LegionConversion == LegionConversion.MenAtArms) {
					MenAtArmsOutputter.OutputMenAtArms(outputName, ck3World.ModFS, ck3World.Characters, ck3World.MenAtArmsTypes);
				}
			}),
			
			DiplomacyOutputter.OutputLeagues(outputPath, ck3World.Diplomacy.Leagues)
		);

		// Localization should be output last, as it uses data written by other outputters.
		LocalizationOutputter.OutputLocalization(outputPath, ck3World);

		OutputPlaysetInfo(ck3World, outputName);
	}

	private static async Task WriteDummyStruggleHistory(string outputPath) {
		Logger.Info("Writing dummy struggles history file...");
		// Just to make sure the history/struggles folder exists.
		string struggleDummyPath = Path.Combine(outputPath, "history/struggles/IRToCK3_dummy.txt");
		await File.WriteAllTextAsync(struggleDummyPath, string.Empty, Encoding.UTF8);
	}

	private static async Task OutputLegendSeeds(string outputPath, LegendSeedCollection legendSeeds) {
		Logger.Info("Writing legend seeds...");
		await File.WriteAllTextAsync(
			Path.Combine(outputPath, "common/legends/legend_seeds/IRtoCK3_all_legend_seeds.txt"),
			PDXSerializer.Serialize(legendSeeds.OrderBy(s => s.Id), indent: "", withBraces: false),
			new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)
		);
	}

	public static void CopyBlankModFilesToOutput(string outputPath, Hash liquidVariables) {
		Logger.Info("Copying blankMod files to output...");
		
		var folderPath = Path.Combine("blankMod", "output");
		if (!Directory.Exists(folderPath)) {
			throw new UserErrorException($"{folderPath} folder not found! Reinstall the converter.");
		}
		SystemUtils.TryCopyFolder(
			folderPath,
			outputPath
		);

		// In the output path, find .liquid files, parse them with DotLiquid and write them back without the .liquid extension.
		// For example, this will convert file.txt.liquid to file.txt and loc.yml.liquid to loc.yml.
		var liquidFiles = Directory.GetFiles(outputPath, "*.liquid", SearchOption.AllDirectories);
		foreach (var liquidFilePath in liquidFiles) {
			if (!liquidFilePath.EndsWith(".liquid", StringComparison.OrdinalIgnoreCase) || liquidFilePath.Length < 7) {
				Logger.Warn($"Skipping unexpected liquid file path: {liquidFilePath}");
				continue;
			}
			var liquidText = File.ReadAllText(liquidFilePath);
			var template = Template.Parse(liquidText);
			var result = template.Render(liquidVariables, CultureInfo.InvariantCulture);
			var renderedFilePath = liquidFilePath[..^7];
			// Write the rendered file and delete the .liquid file. Use UTF8-BOM encoding.
			File.WriteAllText(renderedFilePath, result, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			File.Delete(liquidFilePath);
			Logger.Debug("Converted " + liquidFilePath + " to " + renderedFilePath);
		}
		
		Logger.IncrementProgress();
	}

	public static void ClearOutputModFolder(string outputModPath) {
		Logger.Info("Clearing the output mod folder...");

		var di = new DirectoryInfo(outputModPath);
		if (!di.Exists) {
			return;
		}

		foreach (FileInfo file in di.EnumerateFiles()) {
			file.Delete();
		}
		foreach (DirectoryInfo dir in di.EnumerateDirectories()) {
			// Try 5 times to delete the directory.
			// This is to avoid "The directory not empty" errors resulting from the OS not having
			// finished deleting files in the directory.
			var tries = 0;
			bool success = false;
			while (tries < 5) {
				try {
					dir.Delete(recursive: true);
					success = true;
					break;
				} catch (IOException) {
					Logger.Debug($"Attempt {tries+1} to delete \"{dir.FullName}\" failed.");
					Thread.Sleep(50);
					++tries;
				}
			}
			if (!success) {
				Logger.Error($"Failed to delete \"{dir.FullName}\"!");
			}
		}

		Logger.IncrementProgress();
	}

	internal static string BuildModFileContents(string outputName) {
		var modFileBuilder = new StringBuilder();
		modFileBuilder.AppendLine($"name = \"Converted - {outputName}\"");
		modFileBuilder.AppendLine($"path = \"mod/{outputName}\"");
		modFileBuilder.AppendLine("replace_path=\"common/bookmarks\"");
		modFileBuilder.AppendLine("replace_path=\"common/bookmarks/bookmarks\"");
		modFileBuilder.AppendLine("replace_path=\"common/bookmarks/challenge_characters\"");
		modFileBuilder.AppendLine("replace_path=\"common/culture/cultures\"");
		modFileBuilder.AppendLine("replace_path=\"common/culture/pillars\"");
		modFileBuilder.AppendLine("replace_path=\"common/dna_data\"");
		modFileBuilder.AppendLine("replace_path=\"common/dynasties\"");
		modFileBuilder.AppendLine("replace_path=\"common/dynasty_houses\"");
		modFileBuilder.AppendLine("replace_path=\"common/landed_titles\"");
		modFileBuilder.AppendLine("replace_path=\"common/legends/legend_seeds\"");
		modFileBuilder.AppendLine("replace_path=\"common/religion/religion_types\"");
		modFileBuilder.AppendLine("replace_path=\"common/religion/faith_types\"");
		modFileBuilder.AppendLine("replace_path=\"common/religion/holy_site_types\"");
		modFileBuilder.AppendLine("replace_path=\"common/religion/rite_types\"");
		modFileBuilder.AppendLine("replace_path=\"history/characters\"");
		modFileBuilder.AppendLine("replace_path=\"history/province_mapping\"");
		modFileBuilder.AppendLine("replace_path=\"history/provinces\"");
		modFileBuilder.AppendLine("replace_path=\"history/struggles\"");
		modFileBuilder.AppendLine("replace_path=\"history/titles\"");
		modFileBuilder.AppendLine("replace_path=\"history/wars\"");
		modFileBuilder.AppendLine("replace_path=\"map_data/geographical_regions\"");
		return modFileBuilder.ToString();
	}

	private static void OutputModFile(string outputName) {
		var modText = BuildModFileContents(outputName);

		var modFilePath = Path.Combine("output", $"{outputName}.mod");
		var descriptorFilePath = Path.Combine("output", outputName, "descriptor.mod");
		File.WriteAllText(modFilePath, modText);
		File.WriteAllText(descriptorFilePath, modText);
	}

	public static void CreateModFolder(string outputModPath) {
		SystemUtils.TryCreateFolder(outputModPath);
	}

	private static void CreateFolders(string outputPath) {
		Logger.Info("Creating folders...");

		CreateHistoryFolders(outputPath);
		CreateCommonFolders(outputPath);
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "events"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "gui"));
		CreateLocalizationFolders(outputPath);
		CreateGfxFolders(outputPath);

		Logger.IncrementProgress();
	}

	private static void CreateGfxFolders(string outputPath)
	{
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "gfx", "coat_of_arms", "colored_emblems"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "gfx", "coat_of_arms", "patterns"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "gfx", "coat_of_arms", "textured_emblems"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "gfx", "interface", "bookmarks"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "gfx", "portraits", "portrait_modifiers"));
	}

	private static void CreateLocalizationFolders(string outputPath)
	{
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "localization"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "localization", "replace"));
		foreach (var language in ConverterGlobals.SupportedLanguages) {
			SystemUtils.TryCreateFolder(Path.Combine(outputPath, "localization", language));
			SystemUtils.TryCreateFolder(Path.Combine(outputPath, "localization", "replace", language));
		}
	}

	private static void CreateCommonFolders(string outputPath)
	{
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "bookmarks", "bookmarks"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "bookmarks", "groups"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "bookmark_portraits"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "coat_of_arms", "coat_of_arms"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "culture", "cultures"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "culture", "pillars"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "decisions"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "decisions", "dlc_decisions"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "dna_data"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "dynasties"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "dynasty_houses"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "landed_titles"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "legends", "legend_seeds"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "men_at_arms_types"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "named_colors"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "on_action"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "religion", "holy_site_types"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "religion", "religion_types"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "religion", "faith_types"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "religion", "rite_types"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "scripted_effects"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "scripted_guis"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "common", "scripted_triggers"));
	}

	private static void CreateHistoryFolders(string outputPath)
	{
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "titles"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "characters"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "cultures"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "faiths"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "provinces"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "province_mapping"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "struggles"));
		SystemUtils.TryCreateFolder(Path.Combine(outputPath, "history", "wars"));
	}

	private static void OutputPlaysetInfo(World ck3World, string outputModName) {
		Logger.Info("Outputting CK3 playset info...");

		var modsForPlayset = new OrderedSet<Mod>();
		foreach (var loadedMod in ck3World.LoadedMods) {
			if (loadedMod.Name == "blankMod") {
				modsForPlayset.Add(new Mod(name: $"Converted - {outputModName}", path: outputModName));
			} else {
				modsForPlayset.Add(loadedMod);
			}
		}

		const string outFilePath = "playset_info.txt";
		if (File.Exists(outFilePath)) {
			FileHelper.DeleteWithRetries(outFilePath);
		}
		using var output = FileHelper.OpenWriteWithRetries(outFilePath, Encoding.UTF8);

		foreach (var mod in modsForPlayset) {
			output.WriteLine($"{mod.Name.AddQuotes()}={mod.Path.AddQuotes()}");
		}

		Logger.IncrementProgress();
	}
}
