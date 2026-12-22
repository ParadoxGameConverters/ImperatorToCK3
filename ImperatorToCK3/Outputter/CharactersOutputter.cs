using commonItems;
using commonItems.Mods;
using ImperatorToCK3.CK3.Characters;
using ImperatorToCK3.CommonUtils;
using Open.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ZLinq;

namespace ImperatorToCK3.Outputter;

internal static class CharactersOutputter {
	public static async Task OutputEverything(string outputPath, CharacterCollection characters, Date conversionDate, Date ck3BookmarkDate, ModFilesystem ck3ModFS) {
		await Task.WhenAll(
			OutputCharacters(outputPath, characters, conversionDate, ck3BookmarkDate, ck3ModFS),
			BlankOutHistoricalPortraitModifiers(ck3ModFS, outputPath)
		);
		
		Logger.IncrementProgress();
	}
	
	public static async Task OutputCharacters(string outputPath, CharacterCollection characters, Date conversionDate, Date ck3BookmarkDate, ModFilesystem ck3ModFS) {
		Logger.Info("Writing Characters...");

		// Portrait modifiers need to be outputted before characters themselves,
		// because while outputting the portrait modifiers we're adding character flags to character history.
		// Order by id: the DNA output, the portrait modifier groups and the representative character picked
		// for each group must not depend on the order in which characters were added to the collection
		// (successors are added from parallel work).
		var charactersWithDNA = characters.AsValueEnumerable()
			.Where(c => c.DNA is not null)
			.OrderBy(c => c.Id)
			.ToImmutableList();
		await OutputPortraitModifiers(outputPath, charactersWithDNA, ck3BookmarkDate, ck3ModFS);
		
		var charactersFromIR = characters.AsValueEnumerable().Where(c => c.FromImperator)
			.OrderBy(c => c.Id).ToImmutableList();
		var charactersFromCK3 = characters.AsValueEnumerable().Except(charactersFromIR)
			.OrderBy(c => c.Id).ToImmutableList();
		
		var sb = new StringBuilder();
		const string irCharactersFileName = "IRToCK3_fromImperator.txt";
		var pathForCharactersFromIR = $"{outputPath}/history/characters/{irCharactersFileName}";
		await using var charactersFromIROutput = FileHelper.OpenWriteWithRetries(pathForCharactersFromIR);
		foreach (var character in charactersFromIR) {
			CharacterOutputter.WriteCharacter(sb, character, conversionDate, ck3BookmarkDate);
			// Write chunks directly to avoid an intermediate full-size string allocation per character.
			foreach (var chunk in sb.GetChunks()) {
				await charactersFromIROutput.WriteAsync(chunk);
			}
			sb.Clear();
		}

		const string ck3CharactersFileName = "IRToCK3_fromCK3.txt";
		var pathForCharactersFromCK3 = $"{outputPath}/history/characters/{ck3CharactersFileName}";
		await using var charactersFromCK3Output = FileHelper.OpenWriteWithRetries(pathForCharactersFromCK3, Encoding.UTF8);
		foreach (var character in charactersFromCK3) {
			CharacterOutputter.WriteCharacter(sb, character, conversionDate, ck3BookmarkDate);
			foreach (var chunk in sb.GetChunks()) {
				await charactersFromCK3Output.WriteAsync(chunk);
			}
			sb.Clear();
		}

		// There may have been other character history files due to being in the removable_file_blocks*.txt files.
		// Their contents are already in the characters' history fields, outputted above, so we can remove the extra files.
		HashSet<string> filesToKeep = [irCharactersFileName, ck3CharactersFileName];
		var characterHistoryFiles = Directory.GetFiles(Path.Combine(outputPath, "history/characters"), "*.txt");
		foreach (var file in characterHistoryFiles) {
			if (!filesToKeep.Contains(Path.GetFileName(file))) {
				File.Delete(file);
			}
		}

		await OutputCharactersDNA(outputPath, charactersWithDNA);
	}

	public static async Task BlankOutHistoricalPortraitModifiers(ModFilesystem ck3ModFS, string outputPath) {
		Logger.Info("Blanking out historical portrait modifiers...");

		const string modifiersFilePath = "gfx/portraits/portrait_modifiers/02_all_historical_characters.txt";

		if (ck3ModFS.GetActualFileLocation(modifiersFilePath) is not null) {
			string dummyPath = Path.Combine(outputPath, modifiersFilePath);
			await using var output = FileHelper.OpenWriteWithRetries(dummyPath, Encoding.UTF8);
			await output.WriteLineAsync("# Dummy file to blank out historical portrait modifiers from CK3.");
		}
	}

	private static async Task OutputCharactersDNA(string outputPath, ImmutableList<Character> charactersWithDNA) {
		Logger.Info("Outputting DNA...");

		// Dump all into one file.
		var path = Path.Combine(outputPath, "common/dna_data/IRToCK3_dna_data.txt");
		await using var output = FileHelper.OpenWriteWithRetries(path, Encoding.UTF8);

		var sb = new StringBuilder();
		foreach (var dna in charactersWithDNA.Select(c => c.DNA!).Distinct()) {
			sb.AppendLine($"{dna.Id}={{");
			sb.AppendLine("\tportrait_info={");

			dna.WriteGenes(sb);

			sb.AppendLine("\t}");
			sb.AppendLine("\tenabled=yes");
			sb.AppendLine("}");

			foreach (var chunk in sb.GetChunks()) {
				await output.WriteAsync(chunk);
			}
			sb.Clear();
		}
	}
	
	private static FrozenSet<string> GetValidAccessoryIDs(ModFilesystem ck3ModFS) {
		Logger.Debug("Getting valid CK3 accessory IDs...");
		
		var accessoryIDs = new ConcurrentHashSet<string>();

		var accessoryFilesParser = new Parser(implicitVariableHandling: true);
		accessoryFilesParser.RegisterRegex(CommonRegexes.String, (reader, accessoryId) => {
			accessoryIDs.Add(accessoryId);
			ParserHelpers.IgnoreItem(reader);
		});
		accessoryFilesParser.IgnoreAndLogUnregisteredItems();
		accessoryFilesParser.ParseGameFolder("gfx/portraits/accessories", ck3ModFS, "txt", recursive: true, logFilePaths: false);

		return accessoryIDs.ToFrozenSet();
	}

	private static async Task OutputPortraitModifiers(string outputPath, IReadOnlyCollection<Character> charactersWithDNA, Date ck3BookmarkDate, ModFilesystem ck3ModFS) {
		Logger.Debug("Outputting portrait modifiers...");
		// Enforce hairstyles and beards (otherwise CK3 they will only be used on bookmark screen).
		// https://ck3.paradoxwikis.com/Characters_modding#Changing_appearance_through_scripts
		
		var validAccessoryIDs = GetValidAccessoryIDs(ck3ModFS);
		
		var portraitModifiersOutputPath = Path.Combine(outputPath, "gfx/portraits/portrait_modifiers/IRToCK3_portrait_modifiers.txt");
		await using var output = FileHelper.OpenWriteWithRetries(portraitModifiersOutputPath, Encoding.UTF8);

		await OutputPortraitModifiersForGene("hairstyles", validAccessoryIDs, charactersWithDNA, output, ck3BookmarkDate);
		var malesWithBeards = charactersWithDNA.AsValueEnumerable()
			.Where(c => !c.Female && c.DNA!.AccessoryDNAValues.ContainsKey("beards"))
			.ToImmutableList();
		await OutputPortraitModifiersForGene("beards", validAccessoryIDs, malesWithBeards, output, ck3BookmarkDate);
	}

	private static async Task OutputPortraitModifiersForGene(
		string geneName,
		FrozenSet<string> validAccessoryIDs,
		IReadOnlyCollection<Character> charactersWithDNA,
		TextWriter output,
		Date ck3BookmarkDate
	) {
		var sb = new StringBuilder();

		var charactersByGeneValue = charactersWithDNA.AsValueEnumerable()
			.Where(c => c.DNA!.AccessoryDNAValues.ContainsKey(geneName))
			.GroupBy(c => new {
				c.DNA!.AccessoryDNAValues[geneName].TemplateName,
				c.DNA!.AccessoryDNAValues[geneName].ObjectName,
				AgeSex = c.GetAgeSex(ck3BookmarkDate),
			});
		sb.AppendLine($"IRToCK3_{geneName}_overrides = {{");
		sb.AppendLine("\tusage = game");
		sb.AppendLine("\tselection_behavior = max");
		foreach (var grouping in charactersByGeneValue) {
			var templateName = grouping.Key.TemplateName;
			var accessoryName = grouping.Key.ObjectName;
			string ageSex = grouping.Key.AgeSex;

			var characterFlagName = $"irtock3_pm_{templateName}_obj_{accessoryName}_{ageSex}";
			var characterEffectStr = $"{{ add_character_flag = {characterFlagName} add_character_flag = has_scripted_appearance }}";

			foreach (Character character in grouping) {
				Date effectDate = character.DeathDate ?? ck3BookmarkDate;
				character.History.AddFieldValue(effectDate, "effects", "effect", characterEffectStr);
			}
			
			sb.AppendLine($"\t{templateName}_obj_{accessoryName}_{ageSex} = {{");
			sb.AppendLine("\t\tdna_modifiers = {");
			sb.AppendLine("\t\t\taccessory = {");
			sb.AppendLine("\t\t\t\tmode = add");
			sb.AppendLine($"\t\t\t\tgene = {geneName}");
			sb.AppendLine($"\t\t\t\ttemplate = {templateName}");
			
			if (validAccessoryIDs.Contains(accessoryName)) {
				// From CK3 docs in game\gfx\portraits\portrait_modifiers\example.txt:
				// #accessory = male_headgear_sunglasses #As an alternative to value or range we can point directly at a specific accessory, using the name from the accessory script file
				// #type = female # Specific accessory requires portrait type in order to calculate weights properly
				sb.AppendLine($"\t\t\t\taccessory = {accessoryName}");
				sb.AppendLine($"\t\t\t\ttype = {ageSex}");
			} else {
				sb.AppendLine($"\t\t\t\tvalue = {grouping.AsValueEnumerable().First().DNA!.AccessoryDNAValues[geneName].SliderValueBetween0And1:0.####}");
			}
			sb.AppendLine("\t\t\t}");
			sb.AppendLine("\t\t}");
			
			sb.AppendLine("\t\tweight = {");
			sb.AppendLine("\t\t\tbase = 0");
			sb.AppendLine("\t\t\tmodifier = {");
			sb.AppendLine("\t\t\t\tadd = 999");
			sb.AppendLine($"\t\t\t\thas_character_flag = {characterFlagName}");
			sb.AppendLine("\t\t\t}");
			
			sb.AppendLine("\t\t}");
			sb.AppendLine("\t}");
		}
		sb.AppendLine("}");
		
		await output.WriteAsync(sb.ToString());
	}
}
