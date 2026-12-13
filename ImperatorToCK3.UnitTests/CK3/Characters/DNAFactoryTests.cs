using commonItems;
using ImageMagick;
using ImperatorToCK3.CK3.Characters;
using ImperatorToCK3.CommonUtils.Genes;
using ImperatorCharacter = ImperatorToCK3.Imperator.Characters.Character;
using ImperatorToCK3.Imperator.Characters;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit.Sdk;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Characters;

public sealed class DNAFactoryTests {
	private static void SetNonPublicField(object obj, string fieldName, object value) {
		var field = obj.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
		if (field is null) {
			throw new XunitException($"Could not find field {fieldName} on {obj.GetType().FullName}.");
		}
		field.SetValue(obj, value);
	}

	private static ImperatorCharacter CreateAdultMale(ulong id = 1, params string[] traits) {
		var character = new ImperatorCharacter(id) {
			Female = false,
			Traits = new List<string>(traits)
		};
		SetNonPublicField(character, "<Age>k__BackingField", (uint)30);
		return character;
	}

	private static PortraitData CreatePortraitDataWithEyeAccessoryGeneTemplate(string geneTemplateName) {
		// PortraitData requires a DNA string, but ConvertEyeAccessories only needs AccessoryGenesDict.
		// Use a minimal valid DNA payload (12 bytes) and then populate AccessoryGenesDict directly.
		var dummyDna = Convert.ToBase64String(new byte[12]);
		var portraitData = new PortraitData(dummyDna, new GenesDB()) {
			AccessoryGenesDict = {["eye_accessory"] = new() {
				GeneTemplate = geneTemplateName,
				ObjectName = "dummy",
				GeneTemplateRecessive = geneTemplateName,
				ObjectNameRecessive = "dummy",
			}
		}};
		return portraitData;
	}

	private static GenesDB CreateCk3GenesDbForEyeAccessories() {
		var db = new GenesDB();
		// CK3 accessory gene used for blind eyes (key: eye_accessory, template: blind_eyes)
		db.AccessoryGenes.AddOrReplace(new AccessoryGene(
			"eye_accessory",
			new BufferedReader(
				" = {\n" +
				"  blind_eyes = {\n" +
				"   index = 0\n" +
				"   male = { 1 = blind_obj_a 1 = blind_obj_b }\n" +
				"  }\n" +
				" }\n"
			)
		));

		// CK3 special accessory gene used for eye patch and blindfold (key: special_headgear_spectacles)
		db.SpecialAccessoryGenes.AddOrReplace(new AccessoryGene(
			"special_headgear_spectacles",
			new BufferedReader(
				" = {\n" +
				"  eye_patch = {\n" +
				"   index = 0\n" +
				"   male = { 1 = patch_a 1 = patch_b }\n" +
				"  }\n" +
				"  blindfold = {\n" +
				"   index = 1\n" +
				"   male = { 1 = blindfold_a 1 = blindfold_b }\n" +
				"  }\n" +
				" }\n"
			)
		));

		return db;
	}

	private static T InvokePrivateStatic<T>(string methodName, params object[] args) {
		var method = typeof(DNAFactory).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static);
		if (method is null) {
			throw new MissingMethodException(typeof(DNAFactory).FullName, methodName);
		}

		return (T)method.Invoke(null, args)!;
	}

	private static void InvokePrivateStaticVoid(string methodName, params object[] args) {
		var method = typeof(DNAFactory).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static);
		if (method is null) {
			throw new MissingMethodException(typeof(DNAFactory).FullName, methodName);
		}

		method.Invoke(null, args);
	}

	private static string ComputeMiddleMorphTemplateName(MorphGene gene) {
		return InvokePrivateStatic<string>("ComputeMiddleMorphTemplateName", gene);
	}

	private static Dictionary<string, (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> ComputeAccessoryMiddleValues(AccessoryGene gene) {
		return InvokePrivateStatic<Dictionary<string, (string, WeightBlock, string?)>>("ComputeAccessoryMiddleValues", gene);
	}

	private static AccessoryGeneTemplate ComputeMiddleAccessoryTemplate(AccessoryGene gene) {
		return InvokePrivateStatic<AccessoryGeneTemplate>("ComputeMiddleAccessoryTemplate", gene);
	}

	private static MorphGene CreateMorphGene(string templatesBlock) {
		return new MorphGene("gene_test", new BufferedReader(" = { " + templatesBlock + " }"));
	}

	private static AccessoryGene CreateAccessoryGene(string templatesBlock) {
		return new AccessoryGene("accessory_test", new BufferedReader(" = { " + templatesBlock + " }"));
	}

	[Fact]
	public void ComputeMiddleMorphTemplateName_UsesIndexOrderInsteadOfDeclarationOrder() {
		// Declared out of index order; the middle template is the one in the middle by index.
		var gene = CreateMorphGene(
			"third = { index = 2 } first = { index = 0 } second = { index = 1 }");

		Assert.Equal("second", ComputeMiddleMorphTemplateName(gene));
	}

	[Fact]
	public void ComputeMiddleMorphTemplateName_PrefersVisibleTemplates() {
		// Four templates, two of them invisible. The middle of the visible ones is the third
		// template by index (index 2), not the middle of all four.
		var gene = CreateMorphGene(
			"t0 = { index = 0 } t1 = { index = 1 visible = no } t2 = { index = 2 } t3 = { index = 3 visible = no }");

		Assert.Equal("t2", ComputeMiddleMorphTemplateName(gene));
	}

	[Fact]
	public void ComputeMiddleMorphTemplateName_FallsBackToAllTemplatesWhenNoneAreVisible() {
		var gene = CreateMorphGene(
			"a = { index = 0 visible = no } b = { index = 1 visible = no } c = { index = 2 visible = no }");

		Assert.Equal("b", ComputeMiddleMorphTemplateName(gene));
	}

	[Fact]
	public void ComputeMiddleMorphTemplateName_PicksUpperMiddleForEvenCounts() {
		var gene = CreateMorphGene("a = { index = 0 } b = { index = 1 } c = { index = 2 } d = { index = 3 }");

		// Count / 2 == 2, so the third template by index wins.
		Assert.Equal("c", ComputeMiddleMorphTemplateName(gene));
	}

	[Fact]
	public void ComputeAccessoryMiddleValues_ReturnsMiddleTemplatePerAgeSex() {
		var gene = CreateAccessoryGene(
			"t0 = { index = 0 male = { 1 = obj_a } } t1 = { index = 1 male = { 1 = obj_b } female = { 1 = obj_c } } t2 = { index = 2 }");

		var middleValues = ComputeAccessoryMiddleValues(gene);

		// Count / 2 == 1, so t1 is the middle template and only its weight blocks are exposed.
		Assert.Equal(new[] { "female", "male" }, middleValues.Keys.OrderBy(k => k));
		Assert.Equal("t1", middleValues["male"].TemplateId);
		Assert.Equal("obj_b", middleValues["male"].ObjectName);
		Assert.Equal("t1", middleValues["female"].TemplateId);
		Assert.Equal("obj_c", middleValues["female"].ObjectName);
	}

	[Fact]
	public void ComputeAccessoryMiddleValues_ReturnsNullObjectNameWhenNoMiddleObjectExists() {
		// A weight block whose only weight is zero has no object at 50%.
		var gene = CreateAccessoryGene("t0 = { index = 0 male = { 0 = obj_a } }");

		var middleValues = ComputeAccessoryMiddleValues(gene);

		Assert.True(middleValues.ContainsKey("male"));
		Assert.Null(middleValues["male"].ObjectName);
	}

	[Fact]
	public void ComputeAccessoryMiddleValues_ReturnsEmptyForGeneWithoutTemplates() {
		var gene = CreateAccessoryGene(string.Empty);

		Assert.Empty(ComputeAccessoryMiddleValues(gene));
	}

	[Fact]
	public void ComputeMiddleAccessoryTemplate_ThrowsForGeneWithoutTemplates() {
		// A gene without templates has no middle template. The per-character path recomputes it so
		// the failure stays scoped to that character, as it was before the cache existed.
		// Invoke() wraps the exception the method throws.
		var gene = CreateAccessoryGene(string.Empty);

		var e = Assert.Throws<TargetInvocationException>(() => ComputeMiddleAccessoryTemplate(gene));
		Assert.IsType<ArgumentOutOfRangeException>(e.InnerException);
	}

	[Fact]
	public void ComputeMiddleAccessoryTemplate_PicksUpperMiddleByIndex() {
		var gene = CreateAccessoryGene(
			"t2 = { index = 2 } t0 = { index = 0 } t1 = { index = 1 } t3 = { index = 3 }");

		Assert.Equal("t2", ComputeMiddleAccessoryTemplate(gene).Id);
	}

	[Fact]
	public void ApplyMiddleAccessoryValues_AddsPrecomputedValueForAgeSex() {
		var gene = CreateAccessoryGene("t0 = { index = 0 male = { 1 = obj_a } }");
		var precomputed = PrecomputeFor(gene);
		var accessoryValues = new Dictionary<string, DNAAccessoryGeneValue>();

		ApplyMiddleAccessoryValues([gene], "male", precomputed, accessoryValues);

		var value = Assert.Contains(gene.Id, accessoryValues);
		Assert.Equal("t0", value.TemplateName);
		Assert.Equal("obj_a", value.ObjectName);
	}

	[Fact]
	public void ApplyMiddleAccessoryValues_SkipsGeneWithoutWeightBlockForAgeSex() {
		var gene = CreateAccessoryGene("t0 = { index = 0 male = { 1 = obj_a } }");
		var precomputed = PrecomputeFor(gene);
		var accessoryValues = new Dictionary<string, DNAAccessoryGeneValue>();

		// The gene only has a male weight block, so a female character gets no value for it.
		ApplyMiddleAccessoryValues([gene], "female", precomputed, accessoryValues);

		Assert.Empty(accessoryValues);
	}

	[Fact]
	public void ApplyMiddleAccessoryValues_SkipsGeneWhoseMiddleObjectIsMissing() {
		var gene = CreateAccessoryGene("t0 = { index = 0 male = { 0 = obj_a } }");
		var precomputed = PrecomputeFor(gene);
		var accessoryValues = new Dictionary<string, DNAAccessoryGeneValue>();

		ApplyMiddleAccessoryValues([gene], "male", precomputed, accessoryValues);

		Assert.Empty(accessoryValues);
	}

	[Fact]
	public void ApplyMiddleAccessoryValues_FailsForGeneWithoutTemplates() {
		// The original code indexed the middle template unconditionally, so a template-less gene
		// failed the character's whole DNA generation. That behaviour is preserved.
		var gene = CreateAccessoryGene(string.Empty);
		var accessoryValues = new Dictionary<string, DNAAccessoryGeneValue>();

		var e = Assert.Throws<TargetInvocationException>(
			() => ApplyMiddleAccessoryValues([gene], "male", new(), accessoryValues));
		Assert.IsType<ArgumentOutOfRangeException>(e.InnerException);
		Assert.Empty(accessoryValues);
	}

	private static Dictionary<(string GeneId, string AgeSex), (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> PrecomputeFor(AccessoryGene gene) {
		var precomputed = new Dictionary<(string GeneId, string AgeSex), (string TemplateId, WeightBlock WeightBlock, string? ObjectName)>();
		foreach (var (ageSex, middleValue) in ComputeAccessoryMiddleValues(gene)) {
			precomputed[(gene.Id, ageSex)] = middleValue;
		}
		return precomputed;
	}

	private static void ApplyMiddleAccessoryValues(
		IEnumerable<AccessoryGene> missingAccessoryGenes,
		string ageSex,
		Dictionary<(string GeneId, string AgeSex), (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> precomputedMiddleValues,
		Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		InvokePrivateStaticVoid("ApplyMiddleAccessoryValues", missingAccessoryGenes, ageSex, precomputedMiddleValues, accessoryDNAValues);
	}

	private static MagickImage CreatePaletteImage(int width, int height, IReadOnlyDictionary<(int x, int y), ushort[]> rgbByPixel) {
		var image = new MagickImage(MagickColors.Black, (uint)width, (uint)height);
		var pixels = image.GetPixels();

		foreach (var kvp in rgbByPixel) {
			pixels.SetPixel(kvp.Key.x, kvp.Key.y, kvp.Value);
		}

		return image;
	}

	private static IMagickColor<ushort> ColorAt(IPixelCollection<ushort> pixels, int x, int y) {
		return pixels.GetPixel(x, y).ToColor() ?? throw new InvalidOperationException("Pixel.ToColor() returned null.");
	}

	[Fact]
	public void BuildColorConversionCache_PopulatesCoordinatesForEachPixelColor() {
		// Arrange
		using var image = CreatePaletteImage(
			width: 2,
			height: 2,
			rgbByPixel: new Dictionary<(int x, int y), ushort[]> {
				[(0, 0)] = [65535, 0, 0], // red
				[(1, 0)] = [0, 65535, 0], // green
				[(0, 1)] = [0, 0, 65535], // blue
				[(1, 1)] = [65535, 65535, 0], // yellow
			}
		);
		var pixels = image.GetPixels();

		var dict = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var red = ColorAt(pixels, 0, 0);
		var green = ColorAt(pixels, 1, 0);
		var blue = ColorAt(pixels, 0, 1);
		var yellow = ColorAt(pixels, 1, 1);

		// Act
		InvokePrivateStaticVoid("BuildColorConversionCache", pixels, dict);

		// Assert
		Assert.Equal(4, dict.Count);

		Assert.True(dict.TryGetValue(red, out var redCoords));
		Assert.Equal((ushort)0, redCoords.X);
		Assert.Equal((ushort)0, redCoords.Y);

		Assert.True(dict.TryGetValue(green, out var greenCoords));
		Assert.Equal((ushort)1, greenCoords.X);
		Assert.Equal((ushort)0, greenCoords.Y);

		Assert.True(dict.TryGetValue(blue, out var blueCoords));
		Assert.Equal((ushort)0, blueCoords.X);
		Assert.Equal((ushort)1, blueCoords.Y);

		Assert.True(dict.TryGetValue(yellow, out var yellowCoords));
		Assert.Equal((ushort)1, yellowCoords.X);
		Assert.Equal((ushort)1, yellowCoords.Y);
	}

	[Fact]
	public void GetCoordinatesOfClosestCK3Color_WhenExactMatch_ReturnsExistingCoordinatesWithoutAddingKey() {
		// Arrange
		var dict = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();
		var color = new MagickColor("#ff0000");
		var expected = new DNA.PaletteCoordinates { X = 10, Y = 20 };
		dict[color] = expected;
		var beforeCount = dict.Count;

		// Act
		var actual = InvokePrivateStatic<DNA.PaletteCoordinates>("GetCoordinatesOfClosestCK3Color", color, dict);

		// Assert
		Assert.Equal(expected.X, actual.X);
		Assert.Equal(expected.Y, actual.Y);
		Assert.Equal(beforeCount, dict.Count);
	}

	[Fact]
	public void GetCoordinatesOfClosestCK3Color_WhenMissing_AddsQueryColorToCacheMappedToClosest() {
		// Arrange
		var dict = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var black = new MagickColor("#000000");
		var white = new MagickColor("#ffffff");

		var blackCoords = new DNA.PaletteCoordinates { X = 1, Y = 1 };
		var whiteCoords = new DNA.PaletteCoordinates { X = 2, Y = 2 };

		dict[black] = blackCoords;
		dict[white] = whiteCoords;

		// Near-white (not exactly white)
		var nearWhite = new MagickColor("#fffffe");

		// Act
		var actual = InvokePrivateStatic<DNA.PaletteCoordinates>("GetCoordinatesOfClosestCK3Color", nearWhite, dict);

		// Assert: should map to white
		Assert.Equal(whiteCoords.X, actual.X);
		Assert.Equal(whiteCoords.Y, actual.Y);

		Assert.True(dict.TryGetValue(nearWhite, out var cached));
		Assert.Equal(whiteCoords.X, cached.X);
		Assert.Equal(whiteCoords.Y, cached.Y);
	}

	[Fact]
	public void GetCoordinatesOfClosestCK3Color_UsesEuclideanDistance_SelectsNearest() {
		// Arrange
		var dict = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var red = new MagickColor("#ff0000");
		var green = new MagickColor("#00ff00");

		var redCoords = new DNA.PaletteCoordinates { X = 3, Y = 4 };
		var greenCoords = new DNA.PaletteCoordinates { X = 9, Y = 9 };

		dict[red] = redCoords;
		dict[green] = greenCoords;

		// Closer to red than green
		var nearRed = new MagickColor("#f10000");

		// Act
		var actual = InvokePrivateStatic<DNA.PaletteCoordinates>("GetCoordinatesOfClosestCK3Color", nearRed, dict);

		// Assert
		Assert.Equal(redCoords.X, actual.X);
		Assert.Equal(redCoords.Y, actual.Y);
	}

	[Fact]
	public void GetPaletteCoordinates_MapsIRPalettePixelColorToClosestCK3Coordinates() {
		// Arrange
		using var irImage = CreatePaletteImage(
			width: 4,
			height: 4,
			rgbByPixel: new Dictionary<(int x, int y), ushort[]> {
				[(2, 3)] = [1000, 2000, 3000],
			}
		);
		var irPixels = irImage.GetPixels();
		var irColor = ColorAt(irPixels, 2, 3);

		var ck3Dict = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();
		var expected = new DNA.PaletteCoordinates { X = 123, Y = 456 };
		ck3Dict[irColor] = expected;

		var irCoords = new PaletteCoordinates { X = 2, Y = 3 };

		// Act
		var actual = InvokePrivateStatic<DNA.PaletteCoordinates>("GetPaletteCoordinates", irCoords, irPixels, ck3Dict);

		// Assert
		Assert.Equal(expected.X, actual.X);
		Assert.Equal(expected.Y, actual.Y);
	}

	[Theory]
	[InlineData("eyepatch_1")]
	[InlineData("eyepatch_2")]
	public void ConvertEyeAccessories_EyePatchTemplates_AddSpecialHeadgearSpectacles(string irGeneTemplateName) {
		var character = CreateAdultMale();
		var portraitData = CreatePortraitDataWithEyeAccessoryGeneTemplate(irGeneTemplateName);
		var ck3GenesDb = CreateCk3GenesDbForEyeAccessories();
		var eyeColorCache = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var colorDna = new Dictionary<string, DNAColorGeneValue> {
			["eye_color"] = new DNAColorGeneValue { X = 1, Y = 2, XRecessive = 3, YRecessive = 4 }
		};
		var accessoryDna = new Dictionary<string, DNAAccessoryGeneValue>();

		InvokePrivateStaticVoid(
			"ConvertEyeAccessories",
			character,
			portraitData,
			colorDna,
			accessoryDna,
			ck3GenesDb,
			eyeColorCache
		);

		Assert.True(accessoryDna.TryGetValue("special_headgear_spectacles", out var v));
		Assert.Equal("eye_patch", v.TemplateName);
		Assert.Equal("patch_b", v.ObjectName);
	}

	[Fact]
	public void ConvertEyeAccessories_BlindfoldTemplate_AddsSpecialHeadgearSpectaclesBlindfold() {
		var character = CreateAdultMale();
		var portraitData = CreatePortraitDataWithEyeAccessoryGeneTemplate("blindfold_1");
		var ck3GenesDb = CreateCk3GenesDbForEyeAccessories();
		var eyeColorCache = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var colorDna = new Dictionary<string, DNAColorGeneValue> {
			["eye_color"] = new DNAColorGeneValue { X = 1, Y = 2, XRecessive = 3, YRecessive = 4 }
		};
		var accessoryDna = new Dictionary<string, DNAAccessoryGeneValue>();

		InvokePrivateStaticVoid(
			"ConvertEyeAccessories",
			character,
			portraitData,
			colorDna,
			accessoryDna,
			ck3GenesDb,
			eyeColorCache
		);

		Assert.True(accessoryDna.TryGetValue("special_headgear_spectacles", out var v));
		Assert.Equal("blindfold", v.TemplateName);
		Assert.Equal("blindfold_b", v.ObjectName);
	}

	[Fact]
	public void ConvertEyeAccessories_BlindEyesTemplate_AddsEyeAccessoryBlindEyes() {
		var character = CreateAdultMale();
		var portraitData = CreatePortraitDataWithEyeAccessoryGeneTemplate("blind_eyes");
		var ck3GenesDb = CreateCk3GenesDbForEyeAccessories();
		var eyeColorCache = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var colorDna = new Dictionary<string, DNAColorGeneValue> {
			["eye_color"] = new DNAColorGeneValue { X = 1, Y = 2, XRecessive = 3, YRecessive = 4 }
		};
		var accessoryDna = new Dictionary<string, DNAAccessoryGeneValue>();

		InvokePrivateStaticVoid(
			"ConvertEyeAccessories",
			character,
			portraitData,
			colorDna,
			accessoryDna,
			ck3GenesDb,
			eyeColorCache
		);

		Assert.True(accessoryDna.TryGetValue("eye_accessory", out var v));
		Assert.Equal("blind_eyes", v.TemplateName);
		Assert.Equal("blind_obj_b", v.ObjectName);
	}

	[Fact]
	public void ConvertEyeAccessories_RedEyesTemplate_OverridesEyeColorToRed() {
		var character = CreateAdultMale();
		var portraitData = CreatePortraitDataWithEyeAccessoryGeneTemplate("red_eyes");
		var ck3GenesDb = CreateCk3GenesDbForEyeAccessories();
		var eyeColorCache = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> {
			[new MagickColor("#ff0000")] = new() { X = 100, Y = 200 },
		};

		var original = new DNAColorGeneValue { X = 1, Y = 2, XRecessive = 3, YRecessive = 4 };
		var colorDna = new Dictionary<string, DNAColorGeneValue> {
			["eye_color"] = original
		};
		var accessoryDna = new Dictionary<string, DNAAccessoryGeneValue>();

		InvokePrivateStaticVoid(
			"ConvertEyeAccessories",
			character,
			portraitData,
			colorDna,
			accessoryDna,
			ck3GenesDb,
			eyeColorCache
		);

		Assert.True(colorDna.TryGetValue("eye_color", out var updated));
		Assert.Equal((byte)50, updated.X);
		Assert.Equal((byte)100, updated.Y);
		Assert.Equal(original.XRecessive, updated.XRecessive);
		Assert.Equal(original.YRecessive, updated.YRecessive);
	}

	[Fact]
	public void ConvertEyeAccessories_BlindTrait_AddsBlindEyesAndBlindfold() {
		var character = CreateAdultMale(1, "blind");
		var portraitData = CreatePortraitDataWithEyeAccessoryGeneTemplate("normal_eyes");
		var ck3GenesDb = CreateCk3GenesDbForEyeAccessories();
		var eyeColorCache = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var colorDna = new Dictionary<string, DNAColorGeneValue> {
			["eye_color"] = new() { X = 1, Y = 2, XRecessive = 3, YRecessive = 4 }
		};
		var accessoryDna = new Dictionary<string, DNAAccessoryGeneValue>();

		InvokePrivateStaticVoid(
			"ConvertEyeAccessories",
			character,
			portraitData,
			colorDna,
			accessoryDna,
			ck3GenesDb,
			eyeColorCache
		);

		Assert.True(accessoryDna.TryGetValue("eye_accessory", out var eyes));
		Assert.Equal("blind_eyes", eyes.TemplateName);

		Assert.True(accessoryDna.TryGetValue("special_headgear_spectacles", out var blindfold));
		Assert.Equal("blindfold", blindfold.TemplateName);
	}

	[Fact]
	public void ConvertEyeAccessories_OneEyedTrait_AddsEyePatch() {
		var character = CreateAdultMale(1, "one_eyed");
		var portraitData = CreatePortraitDataWithEyeAccessoryGeneTemplate("normal_eyes");
		var ck3GenesDb = CreateCk3GenesDbForEyeAccessories();
		var eyeColorCache = new ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates>();

		var colorDna = new Dictionary<string, DNAColorGeneValue> {
			["eye_color"] = new DNAColorGeneValue { X = 1, Y = 2, XRecessive = 3, YRecessive = 4 }
		};
		var accessoryDna = new Dictionary<string, DNAAccessoryGeneValue>();

		InvokePrivateStaticVoid(
			"ConvertEyeAccessories",
			character,
			portraitData,
			colorDna,
			accessoryDna,
			ck3GenesDb,
			eyeColorCache
		);

		Assert.True(accessoryDna.TryGetValue("special_headgear_spectacles", out var v));
		Assert.Equal("eye_patch", v.TemplateName);
		Assert.Equal("patch_b", v.ObjectName);
	}
}
