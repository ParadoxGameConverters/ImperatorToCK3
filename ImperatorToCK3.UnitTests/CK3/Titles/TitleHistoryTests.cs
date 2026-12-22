using commonItems;
using commonItems.Mods;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CK3.Titles;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Titles;

public class TitleHistoryTests {
	private const string CK3Root = "TestFiles/TitleHistoryTests/CK3/game";
	private readonly ModFilesystem ck3ModFS = new(CK3Root, new List<Mod>());
	private static readonly Date BookmarkDate = new(867, 1, 1);
	[Fact]
	public void HolderDefaultsToZeroString() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");

		Assert.Equal("0", title.GetHolderId(new Date(867, 1, 1)));
	}

	[Fact]
	public void LiegeIdDefaultsToNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");

		Assert.Null(title.GetLiegeId(new Date(867, 1, 1)));
	}

	[Fact]
	public void GovernmentDefaultsToNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");

		Assert.Null(title.GetGovernment(new Date(867, 1, 1)));
	}

	[Fact]
	public void DevelopmentLevelDefaultsToNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");

		Assert.Null(title.GetDevelopmentLevel(new Date(867, 1, 1)));
	}

	[Fact]
	public void QuotedGovernmentIsLoadedFromHistory() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("c_quoted_gov");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = BookmarkDate }, ck3ModFS);

		Assert.Equal("quoted_government", title.GetGovernment(BookmarkDate));
	}

	[Fact]
	public void NumericDevelopmentLevelIsLoadedFromHistory() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("c_string_dev");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = BookmarkDate }, ck3ModFS);

		Assert.Equal(15, title.GetDevelopmentLevel(BookmarkDate));
	}

	[Fact]
	public void NonNumericDevelopmentLevelIsLoadedAsNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("c_invalid_dev");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = BookmarkDate }, ck3ModFS);

		Assert.Null(title.GetDevelopmentLevel(new Date(800, 1, 1)));
	}

	[Fact]
	public void StringOfItemGovernmentIsReturned() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");
		var date = new Date(867, 1, 1);
		title.History.AddFieldValue(date, "government", "government", new StringOfItem("quoted_government"));

		Assert.Equal("quoted_government", title.GetGovernment(date));
	}

	[Fact]
	public void StringDevelopmentLevelIsParsed() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("c_county");
		var date = new Date(867, 1, 1);
		title.History.AddFieldValue(date, "development_level", "change_development_level", "15");

		Assert.Equal(15, title.GetDevelopmentLevel(date));
	}

	[Fact]
	public void ClericalRegionDefaultsToNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("d_et_title");

		Assert.Null(title.GetClericalRegionId(BookmarkDate));
	}

	[Fact]
	public void ClericalRegionIsLoadedFromDatedHistory() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("d_et_toledo");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = BookmarkDate }, ck3ModFS);

		Assert.Equal("et_867_toledo_region", title.GetClericalRegionId(BookmarkDate));
		Assert.Equal("et_500_toledo_region", title.GetClericalRegionId(new Date(600, 1, 1)));
		Assert.Null(title.GetClericalRegionId(new Date(300, 1, 1)));
		// History after the bookmark date is removed while loading.
		Assert.Equal("et_867_toledo_region", title.GetClericalRegionId(new Date(1200, 1, 1)));
	}

	[Fact]
	public void ClericalRegionNoneIsLoadedAsNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("d_et_eauze");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = new Date(900, 1, 1) }, ck3ModFS);

		Assert.Null(title.GetClericalRegionId(new Date(900, 1, 1)));
	}

	[Fact]
	public void ClericalRegionInitialValueIsLoaded() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("d_et_initial_region");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = BookmarkDate }, ck3ModFS);

		Assert.Equal("et_initial_region", title.GetClericalRegionId(BookmarkDate));
	}

	[Fact]
	public async Task ClericalRegionIsPreservedInOutputHistory() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("d_et_toledo");
		titles.LoadHistory(new Configuration { CK3BookmarkDate = BookmarkDate }, ck3ModFS);

		using var stream = new System.IO.MemoryStream();
		using (var writer = new System.IO.StreamWriter(stream, leaveOpen: true)) {
			await title.OutputHistory(writer);
			await writer.FlushAsync(TestContext.Current.CancellationToken);
		}
		stream.Position = 0;
		using var reader = new System.IO.StreamReader(stream);
		var output = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);

		Assert.Contains("clerical_region = et_867_toledo_region", output);
		Assert.DoesNotContain("et_1178_toledo_region", output);
		Assert.Contains("holder = et_toledo_867_18", output);
		Assert.Contains("government = ecclesiastical_government", output);
	}

	[Fact]
	public void ClearHistoricalChristianTitleHistory_PreservesImperatorOwnedReligiousTitles() {
		var titles = new Title.LandedTitles();
		var vanillaTitle = titles.Add("d_et_toledo");
		var imperatorTitle = titles.Add("d_et_imperator");
		var date = new Date(867, 1, 1);
		typeof(Title).GetProperty(nameof(Title.IsCreatedFromImperator))!.SetValue(imperatorTitle, true);
		imperatorTitle.History.AddFieldValue(date, "holder", "holder", "imperator_holder");
		vanillaTitle.History.AddFieldValue(date, "holder", "holder", "vanilla_holder");

		var religions = new ReligionCollection(titles);
		titles.ClearHistoricalChristianTitleHistory(religions);

		Assert.Equal("0", vanillaTitle.GetHolderId(date));
		Assert.Equal("imperator_holder", imperatorTitle.GetHolderId(date));
	}

	[Fact]
	public void ClearHistoricalChristianTitleHistory_ClearsEcclesiasticalCardinalAndChristianHeadTitlesOnly() {
		var titles = new Title.LandedTitles();
		var ecclesiastical = titles.Add("d_et_toledo");
		var cardinal = titles.Add("d_cd_ostia");
		var papal = titles.Add("k_papal_state");
		var nonChristianHead = titles.Add("d_yungdrung_bon");
		var ordinary = titles.Add("k_france");
		var date = new Date(867, 1, 1);
		foreach (var title in new[] { ecclesiastical, cardinal, papal, nonChristianHead, ordinary }) {
			title.History.AddFieldValue(date, "holder", "holder", "some_holder");
			title.History.AddFieldValue(date, "government", "government", "ecclesiastical_government");
			title.History.AddFieldValue(date, "liege", "liege", "k_liege");
			title.History.AddFieldValue(date, "effects", "effect", new StringOfItem("{ set_variable = { name = x value = y } }"));
		}
		ecclesiastical.History.AddFieldValue(date, "clerical_region", "clerical_region", "et_867_toledo_region");

		var religions = new ReligionCollection(titles);
		var christianity = new Religion("christianity_religion", new BufferedReader("{}"), religions);
		religions.AddOrReplace(christianity);
		christianity.Faiths.AddOrReplace(new Faith("catholic", new FaithData {
			ReligionId = "christianity_religion",
			HeadOfRiteTitleId = "k_papal_state"
		}, christianity));

		titles.ClearHistoricalChristianTitleHistory(religions);

		foreach (var clearedTitle in new[] { ecclesiastical, cardinal, papal }) {
			Assert.Equal("0", clearedTitle.GetHolderId(date));
			Assert.Null(clearedTitle.GetGovernment(date));
			Assert.Null(clearedTitle.GetDeFactoLiege(date));
			Assert.False(clearedTitle.History.Fields.ContainsKey("effects"));
		}
		Assert.Null(ecclesiastical.GetClericalRegionId(date));
		Assert.False(cardinal.History.Fields.ContainsKey("clerical_region"));

		Assert.Equal("some_holder", nonChristianHead.GetHolderId(date));
		Assert.Equal("ecclesiastical_government", nonChristianHead.GetGovernment(date));
		Assert.Equal("some_holder", ordinary.GetHolderId(date));
	}
}