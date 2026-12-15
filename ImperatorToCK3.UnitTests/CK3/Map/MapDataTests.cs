using commonItems.Mods;
using ImperatorToCK3.CommonUtils.Map;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Map;

[Collection("MapTests")]
[CollectionDefinition("MapTests", DisableParallelization = true)]
public class MapDataTests {
	[Fact]
	public void NeighborsDictDefaultsToEmpty() {
		const string ck3Root = "TestFiles/MapData/CK3_1_province_map/game";
		var ck3ModFS = new ModFilesystem(ck3Root, []);
		var data = new MapData(ck3ModFS);
		
		new ulong[] { 0, 1, 2, 3 }.ToList().ForEach(id => Assert.Empty(data.GetNeighborProvinceIds(id)));
	}

	[Fact]
	public void NeighborProvincesCanBeDetermined() {
		const string ck3Root = "TestFiles/MapData/CK3_all_prov_defs/game";
		const ulong byzantionId = 496;

		var ck3ModFS = new ModFilesystem(ck3Root, []);
		var data = new MapData(ck3ModFS);
		Assert.True(data.ProvinceDefinitions.ProvinceToColorDict.ContainsKey(byzantionId));

		var byzantionNeighborProvs = data.GetNeighborProvinceIds(byzantionId);
		var expectedByzantionNeighborProvs = new HashSet<ulong> {
			3761, // Selymbria
			8668, // sea_bosporus
			947 // sea_marmara
			// There is also a dark grey circle in the middle of Byzantion,
			// but the color is not found in definition.csv, so there's no ID to add to neighbors.
		};
		Assert.True(byzantionNeighborProvs.SetEquals(expectedByzantionNeighborProvs));
	}

	[Fact]
	public void ProvinceNotFoundForColorIsLogged() {
		var output = new StringWriter();
		Console.SetOut(output);

		const string ck3Root = "TestFiles/MapData/CK3_all_prov_defs/game";
		var ck3ModFS = new ModFilesystem(ck3Root, []);
		_ = new MapData(ck3ModFS);
		Assert.Contains("Province not found for color (30, 30, 30)", output.ToString());
	}

	[Theory]
	[InlineData(496, 3761, true)] // through land connection
	[InlineData(496, 3759, false)]
	[InlineData(496, 3747, true)] // through water connection
	[InlineData(3761, 3747, true)]
	[InlineData(496, 497, true)] // from adjacencies.csv
	
	public void AreProvincesAdjacentReturnsCorrectValues(ulong prov1Id, ulong prov2Id, bool isAdjacent) {
		const string ck3Root = "TestFiles/MapData/CK3_all_prov_defs/game";
		var ck3ModFS = new ModFilesystem(ck3Root, []);
		var mapData = new MapData(ck3ModFS);
		
		Assert.Equal(isAdjacent, mapData.AreProvinceGroupsAdjacent([prov1Id], [prov2Id]));
	}

	[Fact]
	public void Constructor_RetainsDecodedProvincesMap() {
		const string ck3Root = "TestFiles/MapData/CK3_all_prov_defs/game";
		var mapData = new MapData(new ModFilesystem(ck3Root, []));

		Assert.NotNull(mapData.ProvincesMap);
		Assert.Equal(170, mapData.ProvincesMap.Width);
		Assert.Equal(105, mapData.ProvincesMap.Height);
	}

	[Fact]
	public void BuildNeighborsDict_ConnectsHorizontallyAndVerticallyAdjacentProvinces() {
		byte[] rgb = [
			255, 1, 2, 1, 255, 3,
			2, 3, 255, 1, 2, 3
		];
		var bitmap = ProvinceMapBitmap.FromRgb(2, 2, rgb);
		Dictionary<ProvinceColor, ulong> colorToId = new() {
			[new ProvinceColor(255, 1, 2)] = 1,
			[new ProvinceColor(1, 255, 3)] = 2,
			[new ProvinceColor(2, 3, 255)] = 3,
			[new ProvinceColor(1, 2, 3)] = 4,
		};

		var neighbors = MapData.BuildNeighborsDict(bitmap, colorToId);

		Assert.Equal(4, neighbors.Count);
		Assert.Equal(new HashSet<ulong> { 2, 3 }, neighbors[1]);
		Assert.Equal(new HashSet<ulong> { 1, 4 }, neighbors[2]);
		Assert.Equal(new HashSet<ulong> { 1, 4 }, neighbors[3]);
		Assert.Equal(new HashSet<ulong> { 2, 3 }, neighbors[4]);
	}

	[Fact]
	public void BuildNeighborsDict_IgnoresSameColorAndUnknownColorPixels() {
		// Rows: A A U / A B U, where U is an unknown color.
		byte[] rgb = [
			255, 0, 0, 255, 0, 0, 9, 8, 7,
			255, 0, 0, 0, 255, 0, 9, 8, 7
		];
		var bitmap = ProvinceMapBitmap.FromRgb(3, 2, rgb);
		Dictionary<ProvinceColor, ulong> colorToId = new() {
			[new ProvinceColor(255, 0, 0)] = 1,
			[new ProvinceColor(0, 255, 0)] = 2,
		};

		var neighbors = MapData.BuildNeighborsDict(bitmap, colorToId);

		Assert.Equal(2, neighbors.Count);
		Assert.Equal(new HashSet<ulong> { 2 }, neighbors[1]);
		Assert.Equal(new HashSet<ulong> { 1 }, neighbors[2]);
	}

	[Fact]
	public void BuildNeighborsDict_ConnectsProvincesInSingleColumnMap() {
		byte[] rgb = [
			1, 2, 3,
			4, 5, 6
		];
		var bitmap = ProvinceMapBitmap.FromRgb(1, 2, rgb);
		Dictionary<ProvinceColor, ulong> colorToId = new() {
			[new ProvinceColor(1, 2, 3)] = 10,
			[new ProvinceColor(4, 5, 6)] = 20,
		};

		var neighbors = MapData.BuildNeighborsDict(bitmap, colorToId);

		Assert.Equal(2, neighbors.Count);
		Assert.Equal(new HashSet<ulong> { 20 }, neighbors[10]);
		Assert.Equal(new HashSet<ulong> { 10 }, neighbors[20]);
	}

	[Fact]
	public void BuildNeighborsDict_ConnectsProvincesInSingleRowMap() {
		byte[] rgb = [
			1, 2, 3, 4, 5, 6
		];
		var bitmap = ProvinceMapBitmap.FromRgb(2, 1, rgb);
		Dictionary<ProvinceColor, ulong> colorToId = new() {
			[new ProvinceColor(1, 2, 3)] = 10,
			[new ProvinceColor(4, 5, 6)] = 20,
		};

		var neighbors = MapData.BuildNeighborsDict(bitmap, colorToId);

		Assert.Equal(2, neighbors.Count);
		Assert.Equal(new HashSet<ulong> { 20 }, neighbors[10]);
		Assert.Equal(new HashSet<ulong> { 10 }, neighbors[20]);
	}
}