using commonItems;
using commonItems.Serialization;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.CommonUtils;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ImperatorToCK3.Outputter;
internal static class TitlesOutputter {
	private static async Task OutputTitlesHistory(string outputModPath, Title.LandedTitles titles) {
		//output title history
		var alreadyOutputtedTitles = new HashSet<string>();
		foreach (var title in titles) {
			// first output kingdoms + their de jure vassals to files named after the kingdoms

			if (title.Rank != TitleRank.kingdom || title.DeJureVassals.Count == 0) {
				// title is a not de jure kingdom
				continue;
			}

			var historyOutputPath = Path.Combine(outputModPath, "history", "titles", $"{title.Id}.txt");
			await using var historyOutput = new StreamWriter(historyOutputPath); // output the kingdom's history
			await title.OutputHistory(historyOutput);
			alreadyOutputtedTitles.Add(title.Id);

			// output the kingdom's de jure vassals' history
			// Order the outputted titles first by rank (duchies before counties), then by title ID.
			var deJureVassalsAndBelow = title.GetDeJureVassalsAndBelow()
				.OrderByDescending(t => t.Value.Rank)
				.ThenBy(t => t.Key);
			foreach (var (deJureVassalTitleId, deJureVassal) in deJureVassalsAndBelow) {
				await deJureVassal.OutputHistory(historyOutput);
				alreadyOutputtedTitles.Add(deJureVassalTitleId);
			}
		}

		var otherTitlesPath = Path.Combine(outputModPath, "history", "titles", "00_other_titles.txt");
		await using (var historyOutput = new StreamWriter(otherTitlesPath)) {
			foreach (var title in titles) {
				// output the remaining titles
				if (alreadyOutputtedTitles.Contains(title.Id)) {
					continue;
				}
				await title.OutputHistory(historyOutput);
				alreadyOutputtedTitles.Add(title.Id);
			}
		}
	}

	public static async Task OutputTitles(string outputModPath, Title.LandedTitles titles) {
		Logger.Info("Writing Landed Titles...");

		var sb = new System.Text.StringBuilder();
		foreach (var (name, value) in titles.Variables) {
			sb.AppendLine($"@{name}={value}");
		}

		// titles with a de jure liege will be outputted under the liege
		// Order by id: titles are also created by parallel work (e.g. when splitting disconnected empires),
		// so the order of the collection is not stable between runs.
		var topDeJureTitles = titles
			.Where(t => t.DeJureLiege is null)
			.OrderBy(t => t.Id, System.StringComparer.Ordinal);
		sb.Append(PDXSerializer.Serialize(topDeJureTitles, string.Empty, withBraces: false));

		var outputPath = Path.Combine(outputModPath, "common/landed_titles/00_landed_titles.txt");
		await using var output = FileHelper.OpenWriteWithRetries(outputPath, System.Text.Encoding.UTF8);
		await output.WriteAsync(sb.ToString());

		await OutputTitlesHistory(outputModPath, titles);
		Logger.IncrementProgress();
	}
}