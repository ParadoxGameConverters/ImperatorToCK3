using commonItems;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.Outputter;
using ImperatorToCK3.UnitTests.TestHelpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImperatorToCK3.UnitTests.Outputter;

public class TitlesOutputterTests {
	[Fact]
	public async Task CountyCapitalBaronyIsOutputBeforeTheOtherBaronies() {
		var titles = new Title.LandedTitles();
		// The capital barony is the first one in the county block; its id is the last one alphabetically.
		titles.LoadTitles(
			new BufferedReader("""
				c_test = {
					b_zzz_capital = { province = 1 }
					b_aaa = { province = 2 }
				}
				"""),
			new commonItems.Colors.ColorFactory()
		);

		var outputModPath = Path.Combine(
			Path.GetTempPath(), "ImperatorToCK3_UnitTests", "TitlesOutputter", Guid.NewGuid().ToString("N"));
		try {
			SystemUtils.TryCreateFolder(Path.Combine(outputModPath, "history", "titles"));
			var landedTitlesPath = Path.Combine(outputModPath, "common", "landed_titles", "00_landed_titles.txt");
			SystemUtils.TryCreateFolder(CommonFunctions.GetPath(landedTitlesPath));

			await TitlesOutputter.OutputTitles(outputModPath, titles);

			var text = TextTestUtils.NormalizeNewlines(
				await File.ReadAllTextAsync(landedTitlesPath, TestContext.Current.CancellationToken));

			// CK3 treats the first barony in a county block as the county capital.
			Assert.True(
				text.IndexOf("b_zzz_capital", StringComparison.Ordinal) < text.IndexOf("b_aaa", StringComparison.Ordinal),
				$"Capital barony should be output first. Actual output:{Environment.NewLine}{text}"
			);
		} finally {
			try {
				if (Directory.Exists(outputModPath)) {
					Directory.Delete(outputModPath, recursive: true);
				}
			} catch {
				// Best-effort cleanup only.
			}
		}
	}

	[Fact]
	public async Task TitlesAreOutputted() {
		const string outputModPath = "output/outputMod";

		var titles = new Title.LandedTitles();
		var kingdom = titles.Add("k_kingdom");
		kingdom.History.AddFieldValue(new Date(20, 1, 1), "liege", "liege", 0);

		var duchy = titles.Add("d_duchy");
		duchy.DeJureLiege = kingdom;

		var county = titles.Add("c_county");
		county.DeJureLiege = duchy;

		var barony = titles.Add("b_barony");
		barony.DeJureLiege = county;

		var specialTitle = titles.Add("k_special_title");
		specialTitle.History.AddFieldValue(new Date(20, 1, 1), "holder", "holder", "bob_42");

		var titleHistoryPath = Path.Combine(outputModPath, "history", "titles");
		var kingdomHistoryPath = Path.Combine(titleHistoryPath, "k_kingdom.txt");
		var otherTitlesHistoryPath = Path.Combine(titleHistoryPath, "00_other_titles.txt");
		SystemUtils.TryCreateFolder(titleHistoryPath);

		var landedTitlesPath = Path.Combine(outputModPath, "common", "landed_titles", "00_landed_titles.txt");
		SystemUtils.TryCreateFolder(CommonFunctions.GetPath(landedTitlesPath));

		await TitlesOutputter.OutputTitles(outputModPath, titles);

		Assert.True(File.Exists(kingdomHistoryPath));
		var kingdomHistoryText = await File.ReadAllTextAsync(kingdomHistoryPath, TestContext.Current.CancellationToken);
		Assert.Equal("k_kingdom={\n\t20.1.1 = { liege = 0 }\n}\n", TextTestUtils.NormalizeNewlines(kingdomHistoryText));

		Assert.True(File.Exists(otherTitlesHistoryPath));
		var otherTitlesHistoryText = await File.ReadAllTextAsync(otherTitlesHistoryPath, TestContext.Current.CancellationToken);
		Assert.Equal("k_special_title={\n\t20.1.1 = { holder = bob_42 }\n}\n", TextTestUtils.NormalizeNewlines(otherTitlesHistoryText));

		Assert.True(File.Exists(landedTitlesPath));
		var landedTitlesText = await File.ReadAllTextAsync(landedTitlesPath, TestContext.Current.CancellationToken);
		var expectedLandedTitles = TextTestUtils.NormalizeNewlines("""
		k_kingdom = {
			d_duchy = {
				c_county = {
					b_barony = {
						landless = no
						definite_form = no
						ruler_uses_title_name = no
					}
					landless = no
					definite_form = no
					ruler_uses_title_name = no
				}
				landless = no
				definite_form = no
				ruler_uses_title_name = no
			}
			landless = no
			definite_form = no
			ruler_uses_title_name = no
		}
		k_special_title = {
			landless = no
			definite_form = no
			ruler_uses_title_name = no
		}
		""");
		Assert.Equal(expectedLandedTitles, TextTestUtils.NormalizeNewlines(landedTitlesText));
	}

	[Fact]
	public async Task VariablesAreOutputted() {
		const string outputModPath = "output/outputMod2";
		var titles = new Title.LandedTitles();
		titles.Variables.Add("default_ai_priority", 20);
		titles.Variables.Add("default_ai_aggressiveness", 40);

		var titleHistoryPath = Path.Combine(outputModPath, "history", "titles");
		SystemUtils.TryCreateFolder(titleHistoryPath);
		var landedTitlesPath = Path.Combine(outputModPath, "common", "landed_titles", "00_landed_titles.txt");
		SystemUtils.TryCreateFolder(CommonFunctions.GetPath(landedTitlesPath));

		await TitlesOutputter.OutputTitles(outputModPath, titles);

		Assert.True(File.Exists(landedTitlesPath));
		var landedTitlesText = await File.ReadAllTextAsync(landedTitlesPath, TestContext.Current.CancellationToken);
		var expectedVariables = TextTestUtils.NormalizeNewlines("""
		@default_ai_priority=20
		@default_ai_aggressiveness=40
		""");
		Assert.Equal(expectedVariables, TextTestUtils.NormalizeNewlines(landedTitlesText).TrimEnd());
	}

	[Fact]
	public async Task TitleTypesAreNotOutputtedButEffectiveFlagsAre() {
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				d_knights_templar = { type = title_type_holy_order }
				c_nf_yamato = {}
				d_custom_republic = { type = title_type_republic }
				c_ordinary = {}
				"""),
			new commonItems.Colors.ColorFactory()
		);

		var outputModPath = Path.Combine(
			Path.GetTempPath(), "ImperatorToCK3_UnitTests", "TitlesOutputter", Guid.NewGuid().ToString("N"));
		try {
			SystemUtils.TryCreateFolder(Path.Combine(outputModPath, "history", "titles"));
			var landedTitlesPath = Path.Combine(outputModPath, "common", "landed_titles", "00_landed_titles.txt");
			SystemUtils.TryCreateFolder(CommonFunctions.GetPath(landedTitlesPath));

			await TitlesOutputter.OutputTitles(outputModPath, titles);

			var text = TextTestUtils.NormalizeNewlines(
				await File.ReadAllTextAsync(landedTitlesPath, TestContext.Current.CancellationToken));

			// Neither inferred types nor explicit type declarations are emitted.
			Assert.DoesNotContain("title_type_", text);
			Assert.DoesNotContain("type =", text);

			// Effective flags derived from the type are output so the game sees the same title properties.
			Assert.Contains(TextTestUtils.NormalizeNewlines("""
				d_knights_templar = {
					landless = yes
					definite_form = no
					ruler_uses_title_name = no
				}
				"""), text);
			Assert.Contains(TextTestUtils.NormalizeNewlines("""
				c_nf_yamato = {
					landless = yes
					definite_form = no
					ruler_uses_title_name = no
					noble_family = yes
				}
				"""), text);
			Assert.Contains(TextTestUtils.NormalizeNewlines("""
				d_custom_republic = {
					landless = no
					definite_form = no
					ruler_uses_title_name = no
				}
				"""), text);
			Assert.Contains(TextTestUtils.NormalizeNewlines("""
				c_ordinary = {
					landless = no
					definite_form = no
					ruler_uses_title_name = no
				}
				"""), text);
		} finally {
			try {
				if (Directory.Exists(outputModPath)) {
					Directory.Delete(outputModPath, recursive: true);
				}
			} catch {
				// Best-effort cleanup only.
			}
		}
	}

	[Fact]
	public async Task LandedTitlesAreOutputInIdOrderRegardlessOfInsertionOrder() {
		static async Task<string> OutputLandedTitles(IReadOnlyList<string> addOrder) {
			var titles = new Title.LandedTitles();
			var byId = new System.Collections.Generic.Dictionary<string, Title>(StringComparer.Ordinal);
			foreach (var id in addOrder) {
				byId[id] = titles.Add(id);
			}

			byId["d_two"].DeJureLiege = byId["k_alpha"];
			byId["d_one"].DeJureLiege = byId["k_alpha"];

			var outputModPath = Path.Combine(
				Path.GetTempPath(), "ImperatorToCK3_UnitTests", "TitlesOutputter", Guid.NewGuid().ToString("N"));
			try {
				SystemUtils.TryCreateFolder(Path.Combine(outputModPath, "history", "titles"));
				var landedTitlesPath = Path.Combine(outputModPath, "common", "landed_titles", "00_landed_titles.txt");
				SystemUtils.TryCreateFolder(CommonFunctions.GetPath(landedTitlesPath));

				await TitlesOutputter.OutputTitles(outputModPath, titles);

				return TextTestUtils.NormalizeNewlines(
					await File.ReadAllTextAsync(landedTitlesPath, TestContext.Current.CancellationToken));
			} finally {
				try {
					if (Directory.Exists(outputModPath)) {
						Directory.Delete(outputModPath, recursive: true);
					}
				} catch {
					// Best-effort cleanup only.
				}
			}
		}

		// Titles are created by parallel work too, and de jure vassals are assigned in whatever order that
		// work happens to run, so neither the top level nor the nesting may depend on insertion order.
		var forward = await OutputLandedTitles(["k_alpha", "k_beta", "d_one", "d_two"]);
		var reversed = await OutputLandedTitles(["d_two", "d_one", "k_beta", "k_alpha"]);

		Assert.Equal(forward, reversed);

		// Sanity check that the ordering is by id rather than merely stable.
		Assert.True(forward.IndexOf("k_alpha", StringComparison.Ordinal) < forward.IndexOf("k_beta", StringComparison.Ordinal));
		Assert.True(forward.IndexOf("d_one", StringComparison.Ordinal) < forward.IndexOf("d_two", StringComparison.Ordinal));
	}
}