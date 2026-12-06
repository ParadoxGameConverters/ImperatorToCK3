using commonItems;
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
		var armenianApostolic = MakeProvince(3, faithId: "armenian_apostolic");
		var legacyCoptic = MakeProvince(4, faithId: "coptic");
		var catholic = MakeProvince(5, faithId: "catholic");

		var result = World.GetMiaphysiteProvinces(
			[miaphysitism, copticRite, armenianApostolic, legacyCoptic, catholic],
			Date);

		Assert.Equal(4, result.Count);
		Assert.Contains(miaphysitism, result);
		Assert.Contains(copticRite, result);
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

	private static Religion CreateChristianityWithFaiths(params string[] faithIds) {
		var religions = new ReligionCollection(new Title.LandedTitles());
		var christianity = new Religion("christianity_religion", new BufferedReader("{}"), religions);
		religions.AddOrReplace(christianity);

		foreach (var faithId in faithIds) {
			christianity.Faiths.AddOrReplace(new Faith(
				faithId,
				new FaithData { ReligionId = christianity.Id },
				christianity));
		}

		return christianity;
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
