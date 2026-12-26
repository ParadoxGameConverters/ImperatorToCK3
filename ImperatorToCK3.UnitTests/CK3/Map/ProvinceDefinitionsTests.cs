using commonItems.Mods;
using ImperatorToCK3.CommonUtils.Map;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Map;

[Collection("MapTests")]
[CollectionDefinition("MapTests", DisableParallelization = true)]
public class ProvinceDefinitionsTests {
	[Fact]
	public void DictionariesDefaultToEmpty() {
		const string testCK3Root = "TestFiles/CK3/game";
		var ck3ModFs = new ModFilesystem(testCK3Root, new List<Mod>());
		
		var provDefs = new ProvinceDefinitions();
		provDefs.LoadDefinitions("definition.csv", ck3ModFs);
		
		Assert.Collection(provDefs.ColorToProvinceDict,
			pair1 => {
				(ProvinceColor key, ulong value) = pair1;
				Assert.Equal(new ProvinceColor(42, 3, 128), key);
				Assert.Equal((ulong)1, value);
			},
			pair2 => {
				(ProvinceColor key, ulong value) = pair2;
				Assert.Equal(new ProvinceColor(84, 6, 1), key);
				Assert.Equal((ulong)2, value);
			},
			pair3 => {
				(ProvinceColor key, ulong value) = pair3;
				Assert.Equal(new ProvinceColor(126, 9, 129), key);
				Assert.Equal((ulong)3, value);
			}
		);
		Assert.Collection(provDefs.ProvinceToColorDict,
			pair1 => {
				(ulong key, ProvinceColor value) = pair1;
				Assert.Equal((ulong)1, key);
				Assert.Equal(new ProvinceColor(42, 3, 128), value);
			},
			pair2 => {
				(ulong key, ProvinceColor value) = pair2;
				Assert.Equal((ulong)2, key);
				Assert.Equal(new ProvinceColor(84, 6, 1), value);
			},
			pair3 => {
				(ulong key, ProvinceColor value) = pair3;
				Assert.Equal((ulong)3, key);
				Assert.Equal(new ProvinceColor(126, 9, 129), value);
			}
		);
	}

	[Fact]
	public void ProvinceIdZero_IsNotLoaded() {
		const string testCK3Root = "TestFiles/CK3/game";
		var ck3ModFs = new ModFilesystem(testCK3Root, new List<Mod>());

		var provDefs = new ProvinceDefinitions();
		provDefs.LoadDefinitions("definition.csv", ck3ModFs);

		Assert.False(provDefs.ContainsKey(0));
		Assert.False(provDefs.ProvinceToColorDict.ContainsKey(0));
		Assert.False(provDefs.ColorToProvinceDict.ContainsKey(new ProvinceColor(0, 0, 0)));
		Assert.Equal(3, provDefs.Count);
		Assert.Equal(3, provDefs.ProvinceToColorDict.Count);
		Assert.Equal(3, provDefs.ColorToProvinceDict.Count);
	}

	[Fact]
	public void ProvinceIdZeroWithNonZeroColor_IsNotLoaded() {
		string tempRoot = Path.Combine(Path.GetTempPath(), "ProvDefZeroTest", Guid.NewGuid().ToString("N"));
		string mapDataDir = Path.Combine(tempRoot, "map_data");
		Directory.CreateDirectory(mapDataDir);
		File.WriteAllText(Path.Combine(mapDataDir, "definition.csv"), """
			# comment
			0;10;20;30;x;
			1;0;0;0;x;
			""");
		var modFs = new ModFilesystem(tempRoot, new List<Mod>());
		var provDefs = new ProvinceDefinitions();
		provDefs.LoadDefinitions("definition.csv", modFs);

		Assert.False(provDefs.ContainsKey(0));
		Assert.False(provDefs.ProvinceToColorDict.ContainsKey(0));
		Assert.False(provDefs.ColorToProvinceDict.ContainsKey(new ProvinceColor(10, 20, 30)));
		Assert.True(provDefs.ContainsKey(1));
		Assert.Equal(new ProvinceColor(0, 0, 0), provDefs.ProvinceToColorDict[1]);
		Assert.Equal((ulong)1, provDefs.ColorToProvinceDict[new ProvinceColor(0, 0, 0)]);
		try { Directory.Delete(tempRoot, recursive: true); } catch { }
	}

	[Fact]
	public void ExceptionIsThrownOnUnparseableLine() {
		const string ck3Root = "TestFiles/corruptedCK3/game";
		// this definition.csv has a line with quoted province id
		var ck3ModFs = new ModFilesystem(ck3Root, new List<Mod>());
		Assert.Throws<FormatException>(() => new ProvinceDefinitions().LoadDefinitions("definition.csv", ck3ModFs));
	}

	[Fact]
	public void DuplicateProvinceId_DoesNotThrow() {
		string tempRoot = Path.Combine(Path.GetTempPath(), "ProvDefDupTest", Guid.NewGuid().ToString("N"));
		string mapDataDir = Path.Combine(tempRoot, "map_data");
		Directory.CreateDirectory(mapDataDir);
		File.WriteAllText(Path.Combine(mapDataDir, "definition.csv"), """
			# comment
			1;10;20;30;x;
			1;40;50;60;x;
			2;70;80;90;x;
			""");
		var modFs = new ModFilesystem(tempRoot, new List<Mod>());
		var provDefs = new ProvinceDefinitions();
		Exception? ex = Record.Exception(() => provDefs.LoadDefinitions("definition.csv", modFs));
		Assert.Null(ex);
		Assert.Equal(2, provDefs.Count);
		// Last duplicate should overwrite
		Assert.True(provDefs.ProvinceToColorDict.TryGetValue(1, out ProvinceColor color));
		Assert.Equal(new ProvinceColor(40, 50, 60), color);
		try { Directory.Delete(tempRoot, recursive: true); } catch { }
	}

	[Fact]
	public void DuplicateProvinceColor_DoesNotThrow() {
		string tempRoot = Path.Combine(Path.GetTempPath(), "ProvDefDupColorTest", Guid.NewGuid().ToString("N"));
		string mapDataDir = Path.Combine(tempRoot, "map_data");
		Directory.CreateDirectory(mapDataDir);
		File.WriteAllText(Path.Combine(mapDataDir, "definition.csv"), """
			# comment
			1;10;20;30;x;
			2;10;20;30;x;
			""");
		var modFs = new ModFilesystem(tempRoot, new List<Mod>());
		var provDefs = new ProvinceDefinitions();
		Exception? ex = Record.Exception(() => provDefs.LoadDefinitions("definition.csv", modFs));
		Assert.Null(ex);
		try { Directory.Delete(tempRoot, recursive: true); } catch { }
	}
}