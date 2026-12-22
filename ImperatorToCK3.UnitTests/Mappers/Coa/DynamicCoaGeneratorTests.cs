using ImperatorToCK3.Mappers.CoA;
using System.Collections.Generic;
using Xunit;

namespace ImperatorToCK3.UnitTests.Mappers.CoA;

public sealed class DynamicCoaGeneratorTests {
	[Theory]
	[InlineData(0u, 1874735034u)]
	[InlineData(1u, 1425195803u)]
	[InlineData(935242867u, 22539890u)]
	[InlineData(1068u, 205266827u)]
	public void EngineHash_MatchesKnownVectors(uint seed, uint expected) {
		Assert.Equal(expected, DynamicCoaGenerator.EngineHash(seed));
	}

	[Fact]
	public void EngineHash_MatchesMaxSeedVector() {
		Assert.Equal(1131433402u, DynamicCoaGenerator.EngineHash(0xffffffffu));
	}

	[Fact]
	public void MurmurHash_MatchesY26TagSeed() {
		Assert.Equal(0x14b76aadu, DynamicCoaGenerator.MurmurHash3_32(System.Text.Encoding.ASCII.GetBytes("Y26")));
		Assert.Equal(935242867u, DynamicCoaGenerator.GetDefaultCountryCoaSeed("Y26"));
	}

	[Fact]
	public void PickWeightedIndex_SkipsNonPositiveWeights() {
		// EngineHash(0) % 5 = 1874735034 % 5 = 4, first positive entry crossing 4 is index 2 (weight 4).
		Assert.Equal(2, DynamicCoaGenerator.PickWeightedIndex(new[] { 0, 1, 4 }, 0));
	}

	[Fact]
	public void Parse_PreservesDuplicateKeysAndComparisons() {
		var root = PdxScriptParser.Parse("list = { 1 = a 1 = b special_selection = { trigger = { ROOT.color.hue <= 0.05 } 2 = c } }");
		var list = Assert.IsType<PdxScriptBlock>(root.Find("list"));
		Assert.Equal(3, list.Entries.Count);
		var child = Assert.IsType<PdxScriptBlock>(Assert.Single(list.FindAll("special_selection")));
		var trigger = Assert.IsType<PdxScriptBlock>(child.Find("trigger"));
		var comparison = Assert.IsType<PdxScriptComparison>(trigger.Find("__comparison__"));
		Assert.Equal("<=", comparison.Operator);
		Assert.Equal("ROOT.color.hue", comparison.Left);
	}

	[Fact]
	public void Parse_ParsesNumericVectorsAsBareValues() {
		var root = PdxScriptParser.Parse("instance = { position = { 0.5 0.55 } scale = { 0.85 0.95 } rotation = 180 }");
		var instance = Assert.IsType<PdxScriptBlock>(root.Find("instance"));
		var position = Assert.IsType<PdxScriptBlock>(instance.Find("position"));
		Assert.Equal(2, position.Entries.Count);
		Assert.Equal("0.5", position.Entries[0].Value);
		Assert.Equal("0.55", position.Entries[1].Value);
	}
}
