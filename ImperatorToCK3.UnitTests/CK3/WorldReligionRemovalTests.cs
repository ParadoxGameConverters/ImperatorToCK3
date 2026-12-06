using commonItems;
using commonItems.Colors;
using ImperatorToCK3.CK3.Provinces;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CK3.Titles;
using Xunit;
using World = ImperatorToCK3.CK3.World;

namespace ImperatorToCK3.UnitTests.CK3;

public class WorldReligionRemovalTests {
	private static readonly Date Date = new(1066, 1, 1);

	[Fact]
	public void GetManichaeanProvincesMatchesCurrentFaithId() {
		var province = MakeProvince(1, faithId: "manichaean_faith");

		var result = World.GetManichaeanProvinces([province], Date);

		Assert.Same(province, Assert.Single(result));
	}

	[Fact]
	public void GetManichaeanProvincesMatchesRites() {
		var manichean = MakeProvince(1, riteId: "manichean");
		var mingism = MakeProvince(2, riteId: "mingism");

		var result = World.GetManichaeanProvinces([manichean, mingism], Date);

		Assert.Equal(2, result.Count);
		Assert.Contains(manichean, result);
		Assert.Contains(mingism, result);
	}

	[Fact]
	public void GetManichaeanProvincesMatchesLegacyFaithIds() {
		var manichean = MakeProvince(1, faithId: "manichean");
		var mingism = MakeProvince(2, faithId: "mingism");

		var result = World.GetManichaeanProvinces([manichean, mingism], Date);

		Assert.Equal(2, result.Count);
		Assert.Contains(manichean, result);
		Assert.Contains(mingism, result);
	}

	[Fact]
	public void GetManichaeanProvincesIgnoresOtherFaithsAndRites() {
		var catholic = MakeProvince(1, faithId: "catholic");
		var miaphysitism = MakeProvince(2, faithId: "miaphysitism");
		var orthodoxRite = MakeProvince(3, riteId: "orthodox");

		var result = World.GetManichaeanProvinces([catholic, miaphysitism, orthodoxRite], Date);

		Assert.Empty(result);
	}

	[Fact]
	public void GetMiaphysiteProvincesMatchesCurrentFaithAndRites() {
		var miaphysitism = MakeProvince(1, faithId: "miaphysitism");
		var copticRite = MakeProvince(2, riteId: "coptic_rite");
		var antiochianRite = MakeProvince(3, riteId: "antiochian_rite");
		var ethiopianRite = MakeProvince(4, riteId: "ethiopian_rite");
		var armenianRite = MakeProvince(5, riteId: "armenian_rite");
		var armenianApostolic = MakeProvince(6, faithId: "armenian_apostolic");
		var legacyCoptic = MakeProvince(7, faithId: "coptic");
		var catholic = MakeProvince(8, faithId: "catholic");

		var result = World.GetMiaphysiteProvinces(
			[miaphysitism, copticRite, antiochianRite, ethiopianRite, armenianRite, armenianApostolic, legacyCoptic, catholic],
			Date);

		Assert.Equal(7, result.Count);
		Assert.Contains(miaphysitism, result);
		Assert.Contains(copticRite, result);
		Assert.Contains(antiochianRite, result);
		Assert.Contains(ethiopianRite, result);
		Assert.Contains(armenianRite, result);
		Assert.Contains(armenianApostolic, result);
		Assert.Contains(legacyCoptic, result);
		Assert.DoesNotContain(catholic, result);
	}

	[Fact]
	public void GetNestorianProvincesMatchesFaithAndRiteIds() {
		var nestorianFaith = MakeProvince(1, faithId: "nestorian");
		var nestorianRite = MakeProvince(2, riteId: "nestorian");
		var indianCatholic = MakeProvince(3, faithId: "indian_catholic");
		var miaphysitism = MakeProvince(4, faithId: "miaphysitism");

		var result = World.GetNestorianProvinces([nestorianFaith, nestorianRite, indianCatholic, miaphysitism], Date);

		Assert.Equal(3, result.Count);
		Assert.Contains(nestorianFaith, result);
		Assert.Contains(nestorianRite, result);
		Assert.Contains(indianCatholic, result);
		Assert.DoesNotContain(miaphysitism, result);
	}

	[Fact]
	public void PreferredChristianFaithUsesVanillaChalcedonianFaith() {
		var christianity = CreateChristianityWithFaiths("orthodox", "catholic", "christian_faith");

		var result = World.GetPreferredChristianFaithId(christianity);

		Assert.Equal("christian_faith", result);
	}

	[Fact]
	public void PreferredChristianFaithUsesTfeFaithWhenAvailable() {
		var christianity = CreateChristianityWithFaiths("christian_faith", "nicene");

		var result = World.GetPreferredChristianFaithId(christianity);

		Assert.Equal("nicene", result);
	}

	[Fact]
	public void PreferredChristianFaithFallsBackToOrthodox() {
		var christianity = CreateChristianityWithFaiths("catholic", "orthodox");

		var result = World.GetPreferredChristianFaithId(christianity);

		Assert.Equal("orthodox", result);
	}

	[Theory]
	[InlineData("christianity")]
	[InlineData("catholic")]
	[InlineData("orthodox")]
	[InlineData("apostolic")]
	[InlineData("coptic")]
	[InlineData("nestorian")]
	[InlineData("insular")]
	[InlineData("iconoclast")]
	public void IsImperatorChristianReligionId_RecognizesChristianReligions(string religionId) {
		Assert.True(World.IsImperatorChristianReligionId(religionId));
	}

	[Theory]
	[InlineData("islam")]
	[InlineData("muslim")]
	[InlineData("ashari")]
	[InlineData("maturidi")]
	[InlineData("sunni")]
	[InlineData("shiite")]
	[InlineData("ismaili")]
	[InlineData("ibadi")]
	[InlineData("kharijite")]
	public void IsImperatorMuslimReligionId_RecognizesMuslimReligions(string religionId) {
		Assert.True(World.IsImperatorMuslimReligionId(religionId));
	}

	[Fact]
	public void ImperatorReligionDetection_IgnoresOtherReligions() {
		Assert.False(World.IsImperatorChristianReligionId("islam"));
		Assert.False(World.IsImperatorChristianReligionId("jewish"));
		Assert.False(World.IsImperatorMuslimReligionId("christianity"));
		Assert.False(World.IsImperatorMuslimReligionId("jewish"));
		Assert.False(World.IsImperatorChristianReligionId(null));
		Assert.False(World.IsImperatorMuslimReligionId(string.Empty));
	}

	[Fact]
	public void GetRiteIdUsesLatestEntryAtDate() {
		var province = new Province(1);
		province.SetRiteId("waaqism_pagan", date: null);
		province.SetRiteId("shafii", new Date(1030, 1, 1));

		Assert.Equal("shafii", province.GetRiteId(Date));
	}

	[Fact]
	public void SetFaithIdAndOverrideExistingEntriesRemovesDatedRites() {
		var province = new Province(1);
		province.SetRiteId("waaqism_pagan", date: null);
		province.SetRiteId("shafii", new Date(1030, 1, 1));

		province.SetFaithIdAndOverrideExistingEntries("berber_pagan");

		Assert.Equal("berber_pagan", province.GetFaithId(Date));
		Assert.Null(province.GetRiteId(Date));
	}

	[Fact]
	public void GetFaithAndRiteIdsIncludesRitesOfReligionFaiths() {
		var islam = CreateReligionWithFaiths("islam_religion", "sunni", "shia");
		var colorFactory = new ColorFactory();
		var hanafi = new Rite("hanafi", new BufferedReader("faith=sunni"), islam.ReligionCollection, colorFactory);
		var maliki = new Rite("maliki", new BufferedReader("faith=sunni"), islam.ReligionCollection, colorFactory);
		var ismaili = new Rite("ismaili", new BufferedReader("faith=shia"), islam.ReligionCollection, colorFactory);
		var orthodoxRite = new Rite("orthodox_rite", new BufferedReader("faith=orthodox"), islam.ReligionCollection, colorFactory);

		var result = World.GetFaithAndRiteIds(islam, [hanafi, maliki, ismaili, orthodoxRite]);

		Assert.Equal(5, result.Count);
		Assert.Contains("sunni", result);
		Assert.Contains("shia", result);
		Assert.Contains("hanafi", result);
		Assert.Contains("maliki", result);
		Assert.Contains("ismaili", result);
		Assert.DoesNotContain("orthodox_rite", result);
	}

	[Fact]
	public void PreferredChristianRiteUsesVanillaChalcedonianRite() {
		var christianity = CreateChristianityWithFaiths("orthodox", "catholic", "christian_faith");
		var colorFactory = new ColorFactory();
		var romanRite = new Rite("roman_rite", new BufferedReader("faith=christian_faith"), christianity.ReligionCollection, colorFactory);
		var byzantineRite = new Rite("byzantine_rite", new BufferedReader("faith=orthodox"), christianity.ReligionCollection, colorFactory);

		var result = World.GetPreferredChristianRiteId(christianity, [byzantineRite, romanRite]);

		Assert.Equal("roman_rite", result);
	}

	[Fact]
	public void PreferredChristianRiteUsesDirectlyNamedReplacementRite() {
		var christianity = CreateChristianityWithFaiths("christian_faith");
		var colorFactory = new ColorFactory();
		var romanRite = new Rite("roman_rite", new BufferedReader("faith=christian_faith"), christianity.ReligionCollection, colorFactory);
		var niceneRite = new Rite("nicene", new BufferedReader("faith=christian_faith"), christianity.ReligionCollection, colorFactory);

		var result = World.GetPreferredChristianRiteId(christianity, [romanRite, niceneRite]);

		Assert.Equal("nicene", result);
	}

	[Fact]
	public void PreferredChristianRiteUsesTfeRiteWhenAvailable() {
		var christianity = CreateChristianityWithFaiths("christian_faith", "nicene");
		var colorFactory = new ColorFactory();
		var romanRite = new Rite("roman_rite", new BufferedReader("faith=christian_faith"), christianity.ReligionCollection, colorFactory);
		var niceneRite = new Rite("nicene_rite", new BufferedReader("faith=nicene"), christianity.ReligionCollection, colorFactory);

		var result = World.GetPreferredChristianRiteId(christianity, [romanRite, niceneRite]);

		Assert.Equal("nicene_rite", result);
	}

	[Fact]
	public void PreferredChristianRiteFallsBackToOrthodoxRite() {
		var christianity = CreateChristianityWithFaiths("catholic", "orthodox");
		var colorFactory = new ColorFactory();
		var byzantineRite = new Rite("byzantine_rite", new BufferedReader("faith=orthodox"), christianity.ReligionCollection, colorFactory);
		var catholicRite = new Rite("catholic_rite", new BufferedReader("faith=catholic"), christianity.ReligionCollection, colorFactory);

		var result = World.GetPreferredChristianRiteId(christianity, [catholicRite, byzantineRite]);

		Assert.Equal("byzantine_rite", result);
	}

	private static Religion CreateChristianityWithFaiths(params string[] faithIds) {
		return CreateReligionWithFaiths("christianity_religion", faithIds);
	}

	private static Religion CreateReligionWithFaiths(string religionId, params string[] faithIds) {
		var religions = new ReligionCollection(new Title.LandedTitles());
		var religion = new Religion(religionId, new BufferedReader("{}"), religions);
		religions.AddOrReplace(religion);

		foreach (var faithId in faithIds) {
			religion.Faiths.AddOrReplace(new Faith(
				faithId,
				new FaithData { ReligionId = religion.Id },
				religion));
		}

		return religion;
	}

	private static Province MakeProvince(ulong id, string? faithId = null, string? riteId = null) {
		var province = new Province(id);
		if (faithId is not null) {
			province.SetFaithId(faithId, date: null);
		}
		if (riteId is not null) {
			province.SetRiteId(riteId, date: null);
		}
		return province;
	}
}
