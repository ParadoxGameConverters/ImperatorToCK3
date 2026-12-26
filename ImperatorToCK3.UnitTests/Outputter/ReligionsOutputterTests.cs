using commonItems;
using commonItems.Colors;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.Outputter;
using ImperatorToCK3.UnitTests.TestHelpers;
using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImperatorToCK3.UnitTests.Outputter;

public class ReligionsOutputterTests {
	private static string CreateTempDir() {
		var dir = Path.Combine(Path.GetTempPath(), "ImperatorToCK3_UnitTests", "ReligionsOutputter", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		return dir;
	}

	private static void TryDeleteDir(string dir) {
		try {
			if (Directory.Exists(dir)) {
				Directory.Delete(dir, recursive: true);
			}
		} catch {
			// Best-effort cleanup only.
		}
	}

	private static (ReligionCollection religions, TestCK3LocDB locDB) CreateReligionCollectionWithSites() {
		var landedTitles = new Title.LandedTitles();
		landedTitles.LoadTitles(new BufferedReader("""
			c_test = {
				b_test = { province = 1 }
			}
			"""), new ColorFactory());

		var religions = new ReligionCollection(landedTitles);

		var religion = new Religion("christianity_test", new BufferedReader("{}"), religions);
		religion.Faiths.AddOrReplace(new Faith("faith_test", new FaithData { ReligionId = "christianity_test" }, religion));
		religion.Faiths.AddOrReplace(new Faith("base_game_faith", new FaithData { ReligionId = "christianity_test" }, religion));
		religion.Faiths.AddOrReplace(new Faith("mod_faith", new FaithData { ReligionId = "christianity_test" }, religion));
		religions.AddOrReplace(religion);

		var siteWithCounty = new HolySite("site_county", new BufferedReader("county = c_test"), landedTitles, isFromConverter: true);
		var siteWithoutTitle = new HolySite("site_nowhere", new BufferedReader(string.Empty), landedTitles, isFromConverter: false);
		religions.HolySites.AddOrReplace(siteWithCounty);
		religions.HolySites.AddOrReplace(siteWithoutTitle);

		return (religions, new TestCK3LocDB());
	}

	private static (ReligionCollection religions, TestCK3LocDB locDB) CreateReligionCollectionWithRites() {
		var (religions, locDB) = CreateReligionCollectionWithSites();
		var faith = religions.GetFaith("faith_test");
		Assert.NotNull(faith);

		religions.Rites.AddOrReplace(Rite.CreateMainlineRite(faith));

		var gameRite = new Rite("game_rite", new BufferedReader("""
			{
				faith = faith_test
				color = rgb { 1 2 3 }
				doctrines = { doctrine_test }
				cultures = { roman }
			}
			"""), religions, new ColorFactory());
		religions.Rites.AddOrReplace(gameRite);

		var faithlessRite = new Rite("faithless_rite", new BufferedReader("""
			{
				color = rgb { 4 5 6 }
			}
			"""), religions, new ColorFactory());
		religions.Rites.AddOrReplace(faithlessRite);

		return (religions, locDB);
	}

	[Fact]
	public async Task OutputReligionsAndHolySitesWritesBothFilesAndLoc() {
		var tempDir = CreateTempDir();
		try {
			Directory.CreateDirectory(Path.Combine(tempDir, "common", "religion", "holy_site_types"));
			Directory.CreateDirectory(Path.Combine(tempDir, "common", "religion", "religion_types"));

			var (religions, ck3LocDB) = CreateReligionCollectionWithSites();

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, ck3LocDB);

			var holySitesText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "common", "religion", "holy_site_types", "all_holy_sites.txt"),
				TestContext.Current.CancellationToken);
			Assert.Contains("site_county=", holySitesText, StringComparison.Ordinal);
			Assert.Contains("county = c_test", holySitesText, StringComparison.Ordinal);
			Assert.Contains("site_nowhere=", holySitesText, StringComparison.Ordinal);

			var religionsText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "common", "religion", "religion_types", "IRtoCK3_all_religions.txt"),
				TestContext.Current.CancellationToken);
			Assert.Contains("christianity_test=", religionsText, StringComparison.Ordinal);

			var faithsText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "common", "religion", "faith_types", "IRtoCK3_all_faiths.txt"),
				TestContext.Current.CancellationToken);
			Assert.Contains("faith_test=", faithsText, StringComparison.Ordinal);
			Assert.Contains("faith_details = {", faithsText, StringComparison.Ordinal);
			Assert.Contains("religion = christianity_test", faithsText, StringComparison.Ordinal);

			var faithHistoryText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "history", "faiths", "IRtoCK3_converter_faiths.txt"),
				TestContext.Current.CancellationToken);
			Assert.Contains("faith_test={", faithHistoryText, StringComparison.Ordinal);
			Assert.Contains("base_game_faith={", faithHistoryText, StringComparison.Ordinal);
			Assert.Contains("mod_faith={", faithHistoryText, StringComparison.Ordinal);
			Assert.Equal(3, CountOccurrences(faithHistoryText, "created = yes"));
			Assert.True(faithHistoryText.IndexOf("base_game_faith={", StringComparison.Ordinal) <
			            faithHistoryText.IndexOf("faith_test={", StringComparison.Ordinal));
			Assert.True(faithHistoryText.IndexOf("faith_test={", StringComparison.Ordinal) <
			            faithHistoryText.IndexOf("mod_faith={", StringComparison.Ordinal));

			Assert.Equal("$c_test$", ck3LocDB.GetOrCreateLocBlock("holy_site_site_county_name")["english"]);
			Assert.Equal("Holy site", ck3LocDB.GetOrCreateLocBlock("holy_site_site_nowhere_name")["english"]);

			var effectLoc = ck3LocDB.GetOrCreateLocBlock("holy_site_site_county_effects")["english"];
			Assert.Contains("#weak ($holy_site_site_county_name$)#!", effectLoc, StringComparison.Ordinal);
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	[Fact]
	public async Task OutputFaithHistoryMarksAllFaithsCreatedEvenWithoutConverterFaiths() {
		var tempDir = CreateTempDir();
		try {
			var (religions, locDB) = CreateReligionCollectionWithSites();

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, locDB);

			var faithHistoryText = (await File.ReadAllTextAsync(
				Path.Combine(tempDir, "history", "faiths", "IRtoCK3_converter_faiths.txt"),
				TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
			Assert.Contains("base_game_faith={\n\t1.1.1={\n\t\tcreated = yes\n\t}\n}", faithHistoryText, StringComparison.Ordinal);
			Assert.Contains("mod_faith={\n\t1.1.1={\n\t\tcreated = yes\n\t}\n}", faithHistoryText, StringComparison.Ordinal);
			Assert.DoesNotContain("converter_faith", faithHistoryText, StringComparison.Ordinal);
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	[Fact]
	public async Task OutputFaithHistoryWritesEveryFaithOnlyOnce() {
		var tempDir = CreateTempDir();
		try {
			var (religions, locDB) = CreateReligionCollectionWithSites();
			var secondReligion = new Religion("second_religion", new BufferedReader("{}"), religions);
			secondReligion.Faiths.AddOrReplace(new Faith("second_faith", new FaithData { ReligionId = "second_religion" }, secondReligion));
			religions.AddOrReplace(secondReligion);

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, locDB);

			var faithHistoryText = (await File.ReadAllTextAsync(
				Path.Combine(tempDir, "history", "faiths", "IRtoCK3_converter_faiths.txt"),
				TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
			foreach (string faithId in new[] { "base_game_faith", "faith_test", "mod_faith", "second_faith" }) {
				Assert.Equal(1, CountOccurrences(faithHistoryText, $"{faithId}={{\n"));
			}
			Assert.Equal(4, CountOccurrences(faithHistoryText, "created = yes"));
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	[Fact]
	public async Task OutputReligionsAndHolySitesWritesAllRites() {
		var tempDir = CreateTempDir();
		try {
			var (religions, locDB) = CreateReligionCollectionWithRites();

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, locDB);

			var ritesText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "common", "religion", "rite_types", "IRtoCK3_all_rites.txt"),
				TestContext.Current.CancellationToken);
			Assert.Contains("faith_test=", ritesText, StringComparison.Ordinal);
			Assert.Contains("game_rite=", ritesText, StringComparison.Ordinal);
			Assert.Contains("faithless_rite=", ritesText, StringComparison.Ordinal);
			Assert.Contains("cultures = { roman }", ritesText, StringComparison.Ordinal);
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	[Fact]
	public async Task OutputRitesPreventsAutoCreationForFaithsOmittedFromFaithHistory() {
		var tempDir = CreateTempDir();
		try {
			var landedTitles = new Title.LandedTitles();
			var religions = new ReligionCollection(landedTitles);

			var christianity = new Religion("christianity_religion", new BufferedReader("{}"), religions);
			christianity.Faiths.AddOrReplace(new Faith("christian_faith", new FaithData { ReligionId = "christianity_religion" }, christianity));
			religions.AddOrReplace(christianity);

			var otherReligion = new Religion("other_religion", new BufferedReader("{}"), religions);
			otherReligion.Faiths.AddOrReplace(new Faith("other_faith", new FaithData { ReligionId = "other_religion" }, otherReligion));
			religions.AddOrReplace(otherReligion);

			religions.Rites.AddOrReplace(new Rite("roman_rite", new BufferedReader("faith = christian_faith"), religions, new ColorFactory()));
			religions.Rites.AddOrReplace(new Rite("other_rite", new BufferedReader("faith = other_faith"), religions, new ColorFactory()));

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, new TestCK3LocDB());

			var ritesText = (await File.ReadAllTextAsync(
				Path.Combine(tempDir, "common", "religion", "rite_types", "IRtoCK3_all_rites.txt"),
				TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
			Assert.Contains("roman_rite={\n\tfaith = christian_faith\n\tcreate = no", ritesText, StringComparison.Ordinal);
			Assert.DoesNotContain("other_rite={\n\tfaith = other_faith\n\tcreate = no", ritesText, StringComparison.Ordinal);

			var faithHistoryText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "history", "faiths", "IRtoCK3_converter_faiths.txt"),
				TestContext.Current.CancellationToken);
			Assert.DoesNotContain("christian_faith={", faithHistoryText, StringComparison.Ordinal);
			Assert.Contains("other_faith={", faithHistoryText, StringComparison.Ordinal);
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	[Theory]
	[InlineData("create = yes")]
	[InlineData("create = no")]
	public async Task OutputRitesForcesCreateNoForFaithsOmittedFromFaithHistory(string inputCreateFlag) {
		var tempDir = CreateTempDir();
		try {
			var landedTitles = new Title.LandedTitles();
			var religions = new ReligionCollection(landedTitles);

			var christianity = new Religion("christianity_religion", new BufferedReader("{}"), religions);
			christianity.Faiths.AddOrReplace(new Faith("christian_faith", new FaithData { ReligionId = "christianity_religion" }, christianity));
			religions.AddOrReplace(christianity);

			religions.Rites.AddOrReplace(new Rite("roman_rite", new BufferedReader($"faith = christian_faith\n{inputCreateFlag}"), religions, new ColorFactory()));

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, new TestCK3LocDB());

			var ritesText = await File.ReadAllTextAsync(
				Path.Combine(tempDir, "common", "religion", "rite_types", "IRtoCK3_all_rites.txt"),
				TestContext.Current.CancellationToken);
			Assert.Contains("create = no", ritesText, StringComparison.Ordinal);
			Assert.Equal(1, CountOccurrences(ritesText, "create = "));
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	[Fact]
	public async Task OutputHolySitesKeepsExistingLocalization() {
		var tempDir = CreateTempDir();
		try {
			Directory.CreateDirectory(Path.Combine(tempDir, "common", "religion", "holy_site_types"));
			Directory.CreateDirectory(Path.Combine(tempDir, "common", "religion", "religion_types"));

			var (religions, ck3LocDB) = CreateReligionCollectionWithSites();

			const string customName = "Custom site name";
			ck3LocDB.GetOrCreateLocBlock("holy_site_site_county_name")["english"] = customName;

			await ReligionsOutputter.OutputReligionsAndHolySites(tempDir, religions, ck3LocDB);

			Assert.Equal(customName, ck3LocDB.GetOrCreateLocBlock("holy_site_site_county_name")["english"]);
			Assert.NotEqual(customName, ck3LocDB.GetOrCreateLocBlock("holy_site_site_county_name")["french"]);
			Assert.Equal("$c_test$", ck3LocDB.GetOrCreateLocBlock("holy_site_site_county_name")["french"]);
		} finally {
			TryDeleteDir(tempDir);
		}
	}

	private static int CountOccurrences(string text, string substring) {
		int count = 0;
		int index = 0;
		while ((index = text.IndexOf(substring, index, StringComparison.Ordinal)) >= 0) {
			++count;
			index += substring.Length;
		}
		return count;
	}
}
