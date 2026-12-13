using commonItems;
using commonItems.Mods;
using ImperatorToCK3.CK3.Dynasties;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.Mappers.CoA;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ImperatorToCK3.Outputter;
public static class CoatOfArmsOutputter {
	internal static async Task OutputCoas(string outputModPath, Title.LandedTitles titles, DynastyCollection dynasties, CoaMapper ck3CoaMapper) {
		Logger.Info("Outputting coats of arms...");
		
		// Output variables (like "@smCastleX = 0.27" in vanilla CK3).
		var sb = new System.Text.StringBuilder();
		foreach (var (variableName, variableValue) in ck3CoaMapper.VariablesToOutput) {
			sb.AppendLine($"@{variableName}={variableValue}");
		}

		foreach (var (id, coaDefinition) in GetOutputCoaDefinitions(titles, dynasties, ck3CoaMapper)) {
			sb.AppendLine($"{id}={coaDefinition}");
		}

		var coasPath = Path.Combine(outputModPath, "common/coat_of_arms/coat_of_arms");
		var path = Path.Combine(coasPath, "zzz_IRToCK3_coas.txt");
		await using var coasWriter = new StreamWriter(path);
		await coasWriter.WriteAsync(sb.ToString());

		Logger.IncrementProgress();
	}

	/// <summary>
	/// Returns the CoAs that <see cref="OutputCoas"/> writes to the output mod, as pairs of title or
	/// dynasty id and CoA definition. This is the single source of truth for which CoAs end up in
	/// the output: the emblem filter uses it too, so the two can't drift apart.
	/// </summary>
	internal static IEnumerable<(string Id, string Definition)> GetOutputCoaDefinitions(
		Title.LandedTitles titles,
		DynastyCollection dynasties,
		CoaMapper ck3CoaMapper
	) {
		foreach (var title in titles) {
			var coa = title.CoA;
			if (coa is null) {
				continue;
			}
			
			// If the title's CoA is the same as in CoaMapper, we don't need to output the CoA (because it's already in the CK3 mod filesystem).
			if (ck3CoaMapper.GetCoaForFlagName(title.Id, warnIfMissing: false) == coa) {
				continue;
			}

			yield return (title.Id, coa);
		}

		foreach (var dynasty in dynasties) {
			var coa = dynasty.CoA;
			if (coa is null) {
				continue;
			}

			yield return (dynasty.Id, coa.ToString());
		}
	}

	public static void CopyCoaPatterns(ModFilesystem irModFS, string outputPath) {
		Logger.Info("Copying coats of arms patterns...");
		const string relativePatternsPath = "gfx/coat_of_arms/patterns";

		var filePaths = irModFS.GetAllFilesInFolderRecursive(relativePatternsPath);
		foreach (var fileInfo in filePaths) {
			var destPath = Path.Combine(outputPath, relativePatternsPath, fileInfo.RelativePath);
			SystemUtils.TryCopyFile(fileInfo.AbsolutePath, destPath);
		}

		Logger.IncrementProgress();
	}
}