using commonItems;
using commonItems.Mods;
using ImageMagick;
using ImperatorToCK3.CK3;
using ImperatorToCK3.CK3.Dynasties;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.Mappers.CoA;
using ImperatorToCK3.Outputter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImperatorToCK3.UnitTests.Outputter;

public class CoatOfArmsEmblemsOutputterTests {
	[Fact]
	public async Task CopyEmblemsConvertsColoredCopiesTexturedAndIgnoresUnsupportedExtensions() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			CreateEmblemDirectories(modRoot);
			CreateEmblemDirectories(outputModPath);

			var coloredInputPath = Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "colored_test.png");
			var texturedInputPath = Path.Combine(modRoot, "gfx", "coat_of_arms", "textured_emblems", "textured_test.png");
			CreateSolidPng(coloredInputPath, new MagickColor(0, 20, 30));
			CreateSolidPng(texturedInputPath, new MagickColor(40, 50, 60));
			await File.WriteAllTextAsync(Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "ignored.jpg"), "ignore", TestContext.Current.CancellationToken);
			await File.WriteAllTextAsync(Path.Combine(modRoot, "gfx", "coat_of_arms", "textured_emblems", "ignored.bmp"), "ignore", TestContext.Current.CancellationToken);

			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()));

			var coloredOutputPath = Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems", "colored_test.png");
			Assert.True(File.Exists(coloredOutputPath));
			using (var inputImage = new MagickImage(coloredInputPath))
			using (var outputImage = new MagickImage(coloredOutputPath)) {
				var inputPixel = inputImage.GetPixels().GetPixel(0, 0).ToColor()!;
				var outputPixel = outputImage.GetPixels().GetPixel(0, 0).ToColor()!;
				Assert.True(outputPixel.R > inputPixel.R);
				Assert.Equal(inputPixel.G, outputPixel.G);
				Assert.Equal(inputPixel.B, outputPixel.B);
			}

			var texturedOutputPath = Path.Combine(outputModPath, "gfx", "coat_of_arms", "textured_emblems", "textured_test.png");
			Assert.True(File.Exists(texturedOutputPath));
			Assert.Equal(await File.ReadAllBytesAsync(texturedInputPath, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(texturedOutputPath, TestContext.Current.CancellationToken));

			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems", "ignored.jpg")));
			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "textured_emblems", "ignored.bmp")));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public void ReadCoaDefinitionFilesReturnsContentsOfTextFiles() {
		var tempRoot = CreateTempDir();
		try {
			var coaFolder = Path.Combine(tempRoot, "coat_of_arms");
			Directory.CreateDirectory(coaFolder);
			File.WriteAllText(Path.Combine(coaFolder, "attributed_arms.txt"), """d_a = { colored_emblem = { texture = "ce_a.dds" } }""");
			File.WriteAllText(Path.Combine(coaFolder, "more_arms.txt"), """d_b = { textured_emblem = { texture = "te_b.dds" } }""");
			File.WriteAllText(Path.Combine(coaFolder, "readme.md"), "ignored");

			var definitions = CoatOfArmsEmblemsOutputter.ReadCoaDefinitionFiles(coaFolder);

			Assert.Equal(2, definitions.Count);
			Assert.Contains(definitions, definition => definition.Contains("ce_a.dds"));
			Assert.Contains(definitions, definition => definition.Contains("te_b.dds"));

			var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames(definitions);
			Assert.Equal(new[] { "ce_a.dds", "te_b.dds" }, System.Linq.Enumerable.OrderBy(referenced, name => name));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public void ReadCoaDefinitionFilesReturnsEmptyListForMissingFolder() {
		var tempRoot = CreateTempDir();
		try {
			var definitions = CoatOfArmsEmblemsOutputter.ReadCoaDefinitionFiles(Path.Combine(tempRoot, "does_not_exist"));

			Assert.Empty(definitions);
			Assert.Empty(CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames(definitions));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	/// <summary>
	/// The mod ships CoAs of its own that the converter copies as-is. Their emblems are not part of the
	/// generated CoA definitions, so scanning only the generated ones used to drop them from the output.
	/// </summary>
	[Fact]
	public async Task CopyEmblemsKeepsEmblemsReferencedOnlyByShippedCoas() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			var shippedCoaFolder = Path.Combine(tempRoot, "blankMod", "output", "common", "coat_of_arms", "coat_of_arms");
			CreateEmblemDirectories(modRoot);
			CreateEmblemDirectories(outputModPath);
			Directory.CreateDirectory(shippedCoaFolder);

			CreateSolidPng(Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "generated_ref.dds"), new MagickColor(0, 20, 30));
			CreateSolidPng(Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "shipped_ref.dds"), new MagickColor(0, 20, 30));
			CreateSolidPng(Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "nobody_refs.dds"), new MagickColor(0, 20, 30));
			await File.WriteAllTextAsync(
				Path.Combine(shippedCoaFolder, "attributed_arms.txt"),
				"""d_shipped = { colored_emblem = { texture = "shipped_ref.dds" } }""",
				TestContext.Current.CancellationToken
			);

			var coaDefinitions = new List<string> { """d_generated = { colored_emblem = { texture = "generated_ref.dds" } }""" };
			coaDefinitions.AddRange(CoatOfArmsEmblemsOutputter.ReadCoaDefinitionFiles(shippedCoaFolder));
			var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames(coaDefinitions);

			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()), referenced);

			var coloredEmblemsOutputPath = Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems");
			Assert.True(File.Exists(Path.Combine(coloredEmblemsOutputPath, "generated_ref.dds")));
			Assert.True(File.Exists(Path.Combine(coloredEmblemsOutputPath, "shipped_ref.dds")));
			Assert.False(File.Exists(Path.Combine(coloredEmblemsOutputPath, "nobody_refs.dds")));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	/// <summary>
	/// The referenced set has to cover both the generated CoAs and the CoAs shipped with the mod,
	/// otherwise emblems used only by the shipped ones are dropped from the output.
	/// </summary>
	[Fact]
	public void CollectReferencedEmblemFileNamesReturnsNullWhenNothingIsReferenced() {
		var tempRoot = CreateTempDir();
		try {
			var emptyCoaFolder = Path.Combine(tempRoot, "blankMod", "output", "common", "coat_of_arms", "coat_of_arms");
			Directory.CreateDirectory(emptyCoaFolder);

			// No titles, no dynasties and no shipped CoA definitions: the scan finds nothing. Copying
			// nothing would break every coat of arms, so the caller is told to copy everything.
			var referenced = WorldOutputter.CollectReferencedEmblemFileNames(
				new Title.LandedTitles(),
				new DynastyCollection(),
				new CoaMapper(),
				emptyCoaFolder
			);

			Assert.Null(referenced);
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public void CollectReferencedEmblemFileNamesIncludesGeneratedAndShippedCoas() {
		var tempRoot = CreateTempDir();
		try {
			var shippedCoaFolder = Path.Combine(tempRoot, "blankMod", "output", "common", "coat_of_arms", "coat_of_arms");
			Directory.CreateDirectory(shippedCoaFolder);
			File.WriteAllText(
				Path.Combine(shippedCoaFolder, "99_attributed_arms.txt"),
				"""d_shipped = { colored_emblem = { texture = "ce_shipped.dds" } }"""
			);

			var dynasties = new DynastyCollection();
			dynasties.Add(new Dynasty("dynn_generated", new BufferedReader("name = Generated")) {
				CoA = new StringOfItem("""{ colored_emblem = { texture = "ce_generated.dds" } }""")
			});

			var definitions = CoatOfArmsEmblemsOutputter.ReadCoaDefinitionFiles(shippedCoaFolder);
			Assert.Single(definitions);
			Assert.Equal(new[] { "ce_shipped.dds" }, CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames(definitions));

			var referenced = WorldOutputter.CollectReferencedEmblemFileNames(
				new Title.LandedTitles(),
				dynasties,
				new CoaMapper(),
				shippedCoaFolder
			);

			Assert.NotNull(referenced);
			Assert.Equal(new[] { "ce_generated.dds", "ce_shipped.dds" }, System.Linq.Enumerable.OrderBy(referenced, name => name));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public async Task CopyEmblemsConvertsOnlyReferencedEmblemsWhenGivenASet() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			CreateEmblemDirectories(modRoot);
			CreateEmblemDirectories(outputModPath);

			var referencedColored = Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "referenced.dds");
			var unreferencedColored = Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "unreferenced.dds");
			var referencedTextured = Path.Combine(modRoot, "gfx", "coat_of_arms", "textured_emblems", "referenced.dds");
			var unreferencedTextured = Path.Combine(modRoot, "gfx", "coat_of_arms", "textured_emblems", "unreferenced.dds");
			CreateSolidPng(referencedColored, new MagickColor(0, 20, 30));
			CreateSolidPng(unreferencedColored, new MagickColor(0, 20, 30));
			CreateSolidPng(referencedTextured, new MagickColor(40, 50, 60));
			CreateSolidPng(unreferencedTextured, new MagickColor(40, 50, 60));

			var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
				"""
				d_test = {
					pattern = "pattern_test.dds"
					colored_emblem = { texture = "referenced.dds" color1 = "red" }
					textured_emblem = { texture = "referenced.dds" color1 = "red" }
				}
				"""
			]);

			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()), referenced);

			Assert.True(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems", "referenced.dds")));
			Assert.True(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "textured_emblems", "referenced.dds")));
			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems", "unreferenced.dds")));
			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "textured_emblems", "unreferenced.dds")));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public void GetReferencedEmblemFileNamesCollectsTexturesOfEmblemBlocks() {
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"""
			d_test = {
				pattern = "pattern_horizontal_split_01.dds"
				color1 = "blue"
				colored_emblem = {
					texture = "ce_ship.dds"
					color1 = "yellow"
					instance = { position = { 0.5 0.60 } scale = { 0.75 0.75 } }
				}
				colored_emblem = { texture = "ce_palm.tga" color1 = "white" }
				textured_emblem = { texture = "te_wall.dds" color1 = "grey" }
			}
			"""
		]);

		Assert.Equal(new[] { "ce_palm.tga", "ce_ship.dds", "te_wall.dds" }, System.Linq.Enumerable.OrderBy(referenced, name => name));
	}

	[Fact]
	public void GetReferencedEmblemFileNamesIgnoresPatternsAndNestedInstanceBlocks() {
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"""
			d_test = {
				pattern = "pattern_test.dds"
				colored_emblem = {
					instance = { position = { 0.5 0.5 } }
					texture = "ce_only.dds"
				}
			}
			"""
		]);

		Assert.Equal(new[] { "ce_only.dds" }, referenced);
	}

	[Fact]
	public void GetReferencedEmblemFileNamesReturnsEmptyForCoaWithoutEmblems() {
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"""d_test = { pattern = "pattern_test.dds" color1 = "red" }""",
			""
		]);

		Assert.Empty(referenced);
	}

	[Fact]
	public void GetReferencedEmblemFileNamesHandlesUnquotedTextureValues() {
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"d_test = { colored_emblem = { texture = ce_unquoted.dds } }"
		]);

		Assert.Equal(new[] { "ce_unquoted.dds" }, referenced);
	}

	[Fact]
	public void GetReferencedEmblemFileNamesIgnoresTextureListKeys() {
		// "colored_emblem_texture_lists" and "pattern_texture_lists" are real CK3 keys. Without a
		// word boundary check the scan would treat the list body as a "colored_emblem" block and pull
		// emblems out of it that no CoA actually uses.
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"""
			colored_emblem_texture_lists = {
				charge = {
					10 = "ce_anchor.dds"
					texture = "ce_from_list.dds"
				}
			}
			pattern_texture_lists = {
				solid = "pattern_solid.tga"
			}
			d_test = {
				colored_emblem = { texture = "ce_real.dds" }
			}
			"""
		]);

		Assert.Equal(new[] { "ce_real.dds" }, referenced);
	}

	[Fact]
	public void GetReferencedEmblemFileNamesSkipsKeysThatMerelyContainTexture() {
		// "my_texture" ends in the word "texture" and has a value. Only a real "texture" key may be
		// picked up, otherwise a CoA would be attributed an emblem it never uses (and the real one missed).
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"""
			d_test = {
				colored_emblem = {
					my_texture = "ce_wrong.dds"
					texture = "ce_right.dds"
				}
			}
			"""
		]);

		Assert.Equal(new[] { "ce_right.dds" }, referenced);
	}

	[Fact]
	public void GetReferencedEmblemFileNamesComparesNamesCaseInsensitively() {
		var referenced = CoatOfArmsEmblemsOutputter.GetReferencedEmblemFileNames([
			"""d_test = { colored_emblem = { texture = "CE_Mixed.DDS" } }"""
		]);

		// The set keeps the casing from the definition; it is the lookup that has to be case-insensitive,
		// because a CoA may ask for "CE_Mixed.DDS" while the emblem file is named ce_mixed.dds.
		Assert.True(referenced.Contains("ce_mixed.dds"), "Emblem names should be compared case-insensitively.");
	}

	[Fact]
	public async Task MalformedColoredEmblemsAreSkipped() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			CreateEmblemDirectories(modRoot);
			CreateEmblemDirectories(outputModPath);

			var invalidColoredInputPath = Path.Combine(modRoot, "gfx/coat_of_arms/colored_emblems/broken.png");
			await File.WriteAllBytesAsync(invalidColoredInputPath, [1, 2, 3, 4, 5], TestContext.Current.CancellationToken);

			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()));

			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx/coat_of_arms/colored_emblems/broken.png")));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public async Task ColoredEmblemWriteFailureIsHandledGracefully() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			CreateEmblemDirectories(modRoot);
			// Intentionally do NOT create output directories to cause Write to fail with DirectoryNotFoundException
			Directory.CreateDirectory(outputModPath);

			var coloredInputPath = Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", "colored_test.png");
			CreateSolidPng(coloredInputPath, new MagickColor(10, 20, 30));

			// Should not throw, just log warning and skip
			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()));

			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems", "colored_test.png")));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public async Task TexturedEmblemCopyFailureIsHandledGracefully() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			CreateEmblemDirectories(modRoot);
			// Create only colored output dir, not textured, to cause copy to fail
			Directory.CreateDirectory(Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems"));
			Directory.CreateDirectory(outputModPath);

			var texturedInputPath = Path.Combine(modRoot, "gfx", "coat_of_arms", "textured_emblems", "textured_test.png");
			CreateSolidPng(texturedInputPath, new MagickColor(40, 50, 60));

			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()));

			Assert.False(File.Exists(Path.Combine(outputModPath, "gfx", "coat_of_arms", "textured_emblems", "textured_test.png")));
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	[Fact]
	public async Task CopyEmblemsConvertsMultipleColoredEmblems() {
		var tempRoot = CreateTempDir();
		try {
			var modRoot = Path.Combine(tempRoot, "imperator");
			var outputModPath = Path.Combine(tempRoot, "outputMod");
			CreateEmblemDirectories(modRoot);
			CreateEmblemDirectories(outputModPath);

			var colors = new[] {
				new MagickColor(0, 10, 20), new MagickColor(0, 30, 40), new MagickColor(0, 50, 60),
				new MagickColor(0, 70, 80), new MagickColor(0, 90, 100),
			};
			var inputPaths = new List<string>();
			for (var i = 0; i < colors.Length; ++i) {
				var inputPath = Path.Combine(modRoot, "gfx", "coat_of_arms", "colored_emblems", $"emblem_{i}.png");
				CreateSolidPng(inputPath, colors[i]);
				inputPaths.Add(inputPath);
			}

			await CoatOfArmsEmblemsOutputter.CopyEmblems(outputModPath, new ModFilesystem(modRoot, Array.Empty<Mod>()));

			foreach (var inputPath in inputPaths) {
				var outputPath = Path.Combine(outputModPath, "gfx", "coat_of_arms", "colored_emblems", Path.GetFileName(inputPath));
				Assert.True(File.Exists(outputPath));
				using var inputImage = new MagickImage(inputPath);
				using var outputImage = new MagickImage(outputPath);
				var inputPixel = inputImage.GetPixels().GetPixel(0, 0).ToColor()!;
				var outputPixel = outputImage.GetPixels().GetPixel(0, 0).ToColor()!;
				Assert.True(outputPixel.R > inputPixel.R);
				Assert.Equal(inputPixel.G, outputPixel.G);
				Assert.Equal(inputPixel.B, outputPixel.B);
			}
		} finally {
			TryDeleteDir(tempRoot);
		}
	}

	private static void CreateSolidPng(string path, MagickColor color) {
		using var image = new MagickImage(color, 1, 1);
		image.Write(path);
	}

	private static void CreateEmblemDirectories(string rootPath) {
		Directory.CreateDirectory(Path.Combine(rootPath, "gfx/coat_of_arms/colored_emblems"));
		Directory.CreateDirectory(Path.Combine(rootPath, "gfx/coat_of_arms/textured_emblems"));
	}

	private static string CreateTempDir() {
		var dir = Path.Combine(Path.GetTempPath(), "ImperatorToCK3_UnitTests/CoatOfArmsEmblemsOutputter", Guid.NewGuid().ToString("N"));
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
}