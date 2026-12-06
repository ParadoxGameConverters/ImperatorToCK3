using commonItems;
using ImperatorToCK3.CK3.Provinces;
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
