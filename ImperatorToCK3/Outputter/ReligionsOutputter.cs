using commonItems;
using commonItems.Serialization;
using ImperatorToCK3.CK3;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CommonUtils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ImperatorToCK3.Outputter;

internal static class ReligionsOutputter {
	/// <summary>
	/// Faiths of these religions are only created if a converted character/county follows them.
	/// They are deliberately omitted from faith history so they are not available in the GUI at game start.
	/// </summary>
	private static readonly HashSet<string> religionsWithDeferredFaithCreation = new(StringComparer.Ordinal) {
		"christianity_religion",
		"islam_religion",
		"dualism_religion",
	};

	private static bool ShouldMarkFaithCreatedInHistory(Faith faith) => !religionsWithDeferredFaithCreation.Contains(faith.Religion.Id);

	public static async Task OutputReligionsAndHolySites(string outputModPath, ReligionCollection ck3ReligionCollection, CK3LocDB ck3LocDB) {
		CreateReligionFolders(outputModPath);

		await Task.WhenAll(
			OutputHolySites(outputModPath, ck3ReligionCollection, ck3LocDB),
			OutputReligions(outputModPath, ck3ReligionCollection),
			OutputFaiths(outputModPath, ck3ReligionCollection),
			OutputRites(outputModPath, ck3ReligionCollection),
			OutputFaithHistory(outputModPath, ck3ReligionCollection)
		);
		Logger.IncrementProgress();
	}

	private static void CreateReligionFolders(string outputModPath) {
		foreach (var folder in new[] { "holy_site_types", "religion_types", "faith_types", "rite_types" }) {
			SystemUtils.TryCreateFolder(Path.Combine(outputModPath, "common", "religion", folder));
		}
		SystemUtils.TryCreateFolder(Path.Combine(outputModPath, "history", "faiths"));
	}

	private static async Task OutputHolySites(string outputModPath, ReligionCollection ck3ReligionCollection, CK3LocDB ck3LocDB) {
		Logger.Info("Writing holy sites...");

		var sitesToOutput = ck3ReligionCollection.HolySites.ToArray();
		var sb = new StringBuilder();
		foreach (var site in sitesToOutput) {
			sb.AppendLine($"{site.Id}={PDXSerializer.Serialize(site)}");
		}

		var outputPath = Path.Combine(outputModPath, "common/religion/holy_site_types/all_holy_sites.txt");
		await using var output = FileHelper.OpenWriteWithRetries(outputPath, Encoding.UTF8);
		await output.WriteAsync(sb.ToString());
		sb.Clear();

		// Add localization.
		foreach (var site in ck3ReligionCollection.HolySites) {
			// holy site name
			var siteNameLocBlock = ck3LocDB.GetOrCreateLocBlock($"holy_site_{site.Id}_name");
			
			// holy site effect description
			var siteEffectLocBlock = ck3LocDB.GetOrCreateLocBlock($"holy_site_{site.Id}_effects");
			// CK3 1.20+ renamed the effect loc key from _effect_name to _effects.
			// Reuse existing translations if the new key has no localization yet.
			var legacyEffectLocKey = $"holy_site_{site.Id}_effect_name";
			ck3LocDB.TryGetValue(legacyEffectLocKey, out var legacyEffectLocBlock);
			
			foreach (string language in ConverterGlobals.SupportedLanguages) {
				if (!siteNameLocBlock.HasLocForLanguage(language)) {
					var holySiteTitle = site.BaronyId ?? site.CountyId;
					if (holySiteTitle is not null) {
						siteNameLocBlock[language] = $"${holySiteTitle}$";
					} else {
						siteNameLocBlock[language] = "Holy site"; // fallback
					}
				}

				if (!siteEffectLocBlock.HasLocForLanguage(language)) {
					if (legacyEffectLocBlock is not null && legacyEffectLocBlock.HasLocForLanguage(language)) {
						siteEffectLocBlock[language] = $"${legacyEffectLocKey}$";
					} else {
						siteEffectLocBlock[language] = $"From [holy_site|E] #weak ($holy_site_{site.Id}_name$)#!";
					}
				}
			}
		}
	}

	private static async Task OutputReligions(string outputModPath, ReligionCollection ck3ReligionCollection) {
		Logger.Info("Writing religions...");

		var sb = new StringBuilder();
		foreach (var religion in ck3ReligionCollection) {
			sb.AppendLine($"{religion.Id}={PDXSerializer.Serialize(religion)}");
		}

		var outputPath = Path.Combine(outputModPath, "common/religion/religion_types/IRtoCK3_all_religions.txt");
		await using var output = FileHelper.OpenWriteWithRetries(outputPath, Encoding.UTF8);
		await output.WriteAsync(sb.ToString());
	}

	private static async Task OutputFaiths(string outputModPath, ReligionCollection ck3ReligionCollection) {
		Logger.Info("Writing faiths...");

		var sb = new StringBuilder();
		foreach (var faith in ck3ReligionCollection.Faiths) {
			sb.AppendLine($"{faith.Id}={PDXSerializer.Serialize(faith)}");
		}

		var outputPath = Path.Combine(outputModPath, "common/religion/faith_types/IRtoCK3_all_faiths.txt");
		await using var output = FileHelper.OpenWriteWithRetries(outputPath, Encoding.UTF8);
		await output.WriteAsync(sb.ToString());
	}

	private static async Task OutputRites(string outputModPath, ReligionCollection ck3ReligionCollection) {
		var ritesToOutput = ck3ReligionCollection.Rites.ToArray();
		if (ritesToOutput.Length == 0) {
			return;
		}

		Logger.Info("Writing rites...");

		var sb = new StringBuilder();
		foreach (var rite in ritesToOutput) {
			if (rite.FaithId is not null
				&& ck3ReligionCollection.GetFaith(rite.FaithId) is { } parentFaith
				&& !ShouldMarkFaithCreatedInHistory(parentFaith)) {
				// Scripted rites default to create = yes, which creates their parent faith at game start
				// even when that faith has no created = yes history entry, characters or counties.
				// Defer creation until the rite is referenced in character/county history.
				rite.PreventAutoCreation = true;
			}
			sb.AppendLine($"{rite.Id}={PDXSerializer.Serialize(rite)}");
		}

		var outputPath = Path.Combine(outputModPath, "common/religion/rite_types/IRtoCK3_all_rites.txt");
		await using var output = FileHelper.OpenWriteWithRetries(outputPath, Encoding.UTF8);
		await output.WriteAsync(sb.ToString());
	}

	private static async Task OutputFaithHistory(string outputModPath, ReligionCollection ck3ReligionCollection) {
		var faiths = ck3ReligionCollection.Faiths
			.OrderBy(faith => faith.Id, StringComparer.Ordinal)
			.ToArray();
		if (faiths.Length == 0) {
			return;
		}

		Logger.Info("Writing faith history...");

		var sb = new StringBuilder();
		foreach (var faith in faiths) {
			if (!ShouldMarkFaithCreatedInHistory(faith)) {
				continue;
			}

			sb.AppendLine($"{faith.Id}={{");
			sb.AppendLine("\t1.1.1={");
			// In CK3 1.20+ faiths with no history entries, characters or counties count as
			// non-created and cannot be converted to. Mark every loaded faith created before
			// the earliest bookmark so base game and mod faiths remain selectable.
			sb.AppendLine("\t\tcreated = yes");
			sb.AppendLine("\t}");
			sb.AppendLine("}");
		}

		var outputPath = Path.Combine(outputModPath, "history/faiths/IRtoCK3_converter_faiths.txt");
		await using var output = FileHelper.OpenWriteWithRetries(outputPath, Encoding.UTF8);
		await output.WriteAsync(sb.ToString());
	}
}