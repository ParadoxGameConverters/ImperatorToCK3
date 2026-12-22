using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using commonItems;
using commonItems.Collections;
using commonItems.Mods;
using ImperatorToCK3.CommonUtils;
using ImperatorToCK3.Imperator;
using ImperatorToCK3.UnitTests.TestHelpers;
using Xunit;

namespace ImperatorToCK3.UnitTests.Imperator;

public sealed class WorldTests : IDisposable {
	private readonly string tempRoot;
	private readonly Configuration config;
	private readonly TestImperatorWorld world;

	public WorldTests() {
		tempRoot = Path.Combine(Path.GetTempPath(), "IRToCK3Tests", nameof(WorldTests), Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(tempRoot);

		config = new Configuration {
			ImperatorPath = "TestFiles/Imperator",
			ImperatorDocPath = Path.Combine(tempRoot, "ImperatorDocuments"),
			SaveGamePath = Path.Combine(tempRoot, "test-save.rome")
		};
		Directory.CreateDirectory(config.ImperatorDocPath);
		File.WriteAllText(config.SaveGamePath, string.Empty);

		world = new TestImperatorWorld(config);
	}

	public void Dispose() {
		try {
			Directory.Delete(tempRoot, recursive: true);
		} catch {
			// best effort cleanup
		}
	}

	[Fact]
	public void ModLoaderLoadMods_throwsWhenModsDirectoryIsMissing() {
		// Reproduces the "Mods directory path is invalid!" crash: commonItems' ModLoader requires
		// <I:R documents>/mod to exist and never creates it. I:R only creates that folder once a mod is installed.
		var documentsPath = Path.Combine(tempRoot, "ImperatorDocumentsWithoutModFolder");
		Directory.CreateDirectory(documentsPath);
		List<Mod> incomingMods = [new Mod(string.Empty, "mod/some_mod.mod")];

		var exception = Assert.Throws<DirectoryNotFoundException>(
			() => new ModLoader().LoadMods(documentsPath, incomingMods, config.IRVersion, throwForOutOfDateMods: false));

		Assert.Contains("Mods directory path is invalid", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void LoadUsableMods_createsMissingModsDirectory() {
		var documentsPath = Path.Combine(tempRoot, "ImperatorDocumentsWithoutMods");
		Directory.CreateDirectory(documentsPath);
		var localConfig = new Configuration { ImperatorDocPath = documentsPath };

		var usableMods = World.LoadUsableMods(localConfig, [new Mod(string.Empty, "mod/some_mod.mod")]);

		Assert.Empty(usableMods);
		Assert.True(Directory.Exists(Path.Combine(documentsPath, "mod")));
	}

	[Fact]
	public void LoadUsableMods_loadsModFromExistingModsDirectory() {
		var documentsPath = Path.Combine(tempRoot, "ImperatorDocumentsWithMod");
		var modsDirectoryPath = Path.Combine(documentsPath, "mod");
		Directory.CreateDirectory(Path.Combine(modsDirectoryPath, "themod"));
		File.WriteAllText(Path.Combine(modsDirectoryPath, "themod.mod"), """
			name="The Mod"
			path="mod/themod"
			""");
		var localConfig = new Configuration { ImperatorDocPath = documentsPath };

		var usableMods = World.LoadUsableMods(localConfig, [new Mod(string.Empty, "mod/themod.mod")]);

		var loadedMod = Assert.Single(usableMods);
		Assert.Equal("The Mod", loadedMod.Name);
	}

	[Fact]
	public void LoadUsableMods_doesNotCreateModsDirectoryWhenSaveUsesNoMods() {
		var documentsPath = Path.Combine(tempRoot, "ImperatorDocumentsNoModsUsed");
		Directory.CreateDirectory(documentsPath);
		var localConfig = new Configuration { ImperatorDocPath = documentsPath };

		var usableMods = World.LoadUsableMods(localConfig, []);

		Assert.Empty(usableMods);
		Assert.False(Directory.Exists(Path.Combine(documentsPath, "mod")));
	}

	[Fact]
	public void VerifySave_DoesNotThrowArgumentOutOfRangeForSmallHeader() {
		string savePath = Path.Combine(tempRoot, "verify_test.rome");
		// Create a 65536-byte save that starts with SAV and newline.
		byte[] data = new byte[65536];
		data[0] = (byte)'S';
		data[1] = (byte)'A';
		data[2] = (byte)'V';
		data[3] = (byte)'1';
		data[4] = (byte)'\n';
		// Leave rest as zeros. Previously loop i=0 with i-2 would throw.
		File.WriteAllBytes(savePath, data);

		var method = typeof(World).GetMethod("VerifySave", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(method);
		Exception? ex = Record.Exception(() => method!.Invoke(world, [savePath]));
		// Should not throw ArgumentOutOfRangeException (fixed loop starts at 2). May throw InvalidDataException for other reasons, but not ArgumentOutOfRange.
		Assert.True(ex is null || ex.InnerException is not ArgumentOutOfRangeException, $"Unexpected ArgumentOutOfRange: {ex}");
	}

	[Fact]
	public void LoadPlayerCountries_WithUnknownCountryId_DoesNotThrow() {
		OrderedSet<string> log = [];
		var method = typeof(World).GetMethod("LoadPlayerCountries", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(method);
		object? delObj = method!.Invoke(world, [log]);
		Assert.NotNull(delObj);
		Delegate del = (Delegate)delObj!;
		// Reader contains a country id that doesn't exist.
		var reader = new BufferedReader("country=999999");
		Exception? ex = Record.Exception(() => del.DynamicInvoke(reader));
		Assert.Null(ex);
		Assert.Empty(log);
	}

	[Fact]
	public void ParsePreImperatorRulers_WithMissingCountry_DoesNotThrow() {
		string tempFile = Path.Combine(tempRoot, "chars_prehistory_test.txt");
		File.WriteAllText(tempFile, """
			ruler = {
				country = 999999
				name = "Test Ruler"
				tag = TAG
				character = 123
				start_date = 1.1.1
			}
			""");
		var method = typeof(World).GetMethod("ParsePreImperatorRulers", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(method);
		Exception? ex = Record.Exception(() => method!.Invoke(world, [tempFile, "warn"]));
		Assert.Null(ex);
	}

	[Fact]
	public void AnyReligionUsedInSave_IgnoresReligionThatIsDefinedButUnused() {
		world.Religions.AddOrReplace(new ImperatorToCK3.Imperator.Religions.Religion(
			"christianity", new OrderedDictionary<string, double>()));

		Assert.False(world.AnyReligionUsedInSave(id => id == "christianity"));
	}

	[Fact]
	public void AnyReligionUsedInSave_DetectsReligionOnCharacter() {
		world.Characters.Add(new ImperatorToCK3.Imperator.Characters.Character(1) { Religion = "christianity" });

		Assert.True(world.AnyReligionUsedInSave(id => id == "christianity"));
	}

	[Fact]
	public void AnyReligionUsedInSave_DetectsReligionOnCountry() {
		var country = ImperatorToCK3.Imperator.Countries.Country.Parse(new BufferedReader("religion=christianity"), 1);
		world.Countries.Add(country);

		Assert.True(world.AnyReligionUsedInSave(id => id == "christianity"));
	}

	[Fact]
	public void AnyReligionUsedInSave_DetectsReligionOnPreImperatorRulerTerm() {
		var country = ImperatorToCK3.Imperator.Countries.Country.Parse(new BufferedReader("tag=TST"), 1);
		country.RulerTerms.Add(new ImperatorToCK3.Imperator.Countries.RulerTerm {
			PreImperatorRuler = new ImperatorToCK3.Imperator.Countries.RulerTerm.PreImperatorRulerInfo {
				Religion = "christianity"
			}
		});
		world.Countries.Add(country);

		Assert.True(world.AnyReligionUsedInSave(id => id == "christianity"));
	}

	[Fact]
	public void AnyReligionUsedInSave_DetectsReligionOnProvince() {
		world.Provinces.Add(new ImperatorToCK3.Imperator.Provinces.Province(1) { ReligionId = "christianity" });

		Assert.True(world.AnyReligionUsedInSave(id => id == "christianity"));
	}

	[Fact]
	public void AnyReligionUsedInSave_DetectsReligionOnPop() {
		var pops = (ImperatorToCK3.Imperator.Pops.PopCollection)typeof(World)
			.GetField("pops", BindingFlags.Instance | BindingFlags.NonPublic)!
			.GetValue(world)!;
		pops.Add(new ImperatorToCK3.Imperator.Pops.Pop(1) { Religion = "christianity" });

		Assert.True(world.AnyReligionUsedInSave(id => id == "christianity"));
	}
}
