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
	public void PathContainsCyrillicCharacters_detectsCyrillicCharactersInPath() {
		var method = typeof(World).GetMethod("PathContainsCyrillicCharacters", BindingFlags.Static | BindingFlags.NonPublic);
		Assert.NotNull(method);

		Assert.True((bool)method!.Invoke(null, new object?[] { @"C:\Папка\ImperatorDocuments" })!);
		Assert.False((bool)method.Invoke(null, new object?[] { @"C:\ImperatorDocuments" })!);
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
	public void OutputContinueGameJson_canOverwriteReadOnlyFile() {
		var continueGamePath = Path.Combine(config.ImperatorDocPath, "continue_game.json");
		File.WriteAllText(continueGamePath, "old content");
		SetFileReadOnly(continueGamePath);

		var result = (bool)InvokeWorldMethod("OutputContinueGameJson", config)!;

		Assert.True(result);
		Assert.Contains("\"title\":\t\"test-save\"", File.ReadAllText(continueGamePath), StringComparison.Ordinal);
		// New file must be writable on all platforms.
		Assert.True(IsFileWritable(continueGamePath));
	}

	[Fact]
	public void LaunchImperatorToExportCountryFlags_skipsLaunchWhenContinueGameJsonCannotBeWritten() {
		Directory.CreateDirectory(Path.Combine(config.ImperatorDocPath, "continue_game.json"));

		var exception = Record.Exception(() => InvokeWorldMethod("LaunchImperatorToExportCountryFlags", config));

		Assert.Null(exception);
		Assert.False(File.Exists(Path.Combine(config.ImperatorDocPath, "dlc_load.json")));
	}

	[Fact]
	public void OutputContinueGameJson_createsBackupWhenFileExists() {
		var continueGamePath = Path.Combine(config.ImperatorDocPath, "continue_game.json");
		var originalContent = "original continue_game content";
		File.WriteAllText(continueGamePath, originalContent);

		var result = (bool)InvokeWorldMethod("OutputContinueGameJson", config)!;

		Assert.True(result);
		var backupPath = continueGamePath + ".backup";
		Assert.True(File.Exists(backupPath));
		Assert.Equal(originalContent, File.ReadAllText(backupPath));
		Assert.NotEqual(originalContent, File.ReadAllText(continueGamePath)); // New file should be different
	}

	[Fact]
	public void OutputDlcLoadJson_createsBackupWhenFileExists() {
		var dlcLoadPath = Path.Combine(config.ImperatorDocPath, "dlc_load.json");
		var originalContent = "original dlc_load content";
		File.WriteAllText(dlcLoadPath, originalContent);

		var result = (bool)InvokeWorldMethod("OutputDlcLoadJson", config)!;

		Assert.True(result);
		var backupPath = dlcLoadPath + ".backup";
		Assert.True(File.Exists(backupPath));
		Assert.Equal(originalContent, File.ReadAllText(backupPath));
		Assert.NotEqual(originalContent, File.ReadAllText(dlcLoadPath)); // New file should be different
	}

	[Fact]
	public void ExtractDynamicCoatsOfArms_restoresBackupFilesAfterCompletion() {
		var continueGamePath = Path.Combine(config.ImperatorDocPath, "continue_game.json");
		var dlcLoadPath = Path.Combine(config.ImperatorDocPath, "dlc_load.json");
		var originalContinueContent = "original continue_game";
		var originalDlcContent = "original dlc_load";
		
		// Create original files
		File.WriteAllText(continueGamePath, originalContinueContent);
		File.WriteAllText(dlcLoadPath, originalDlcContent);
		
		// Simulate what OutputContinueGameJson and OutputDlcLoadJson do: backup then write new
		File.Move(continueGamePath, continueGamePath + ".backup", overwrite: true);
		File.WriteAllText(continueGamePath, "modified continue_game");
		
		File.Move(dlcLoadPath, dlcLoadPath + ".backup", overwrite: true);
		File.WriteAllText(dlcLoadPath, "modified dlc_load");
		
		// Call ExtractDynamicCoatsOfArms which should restore files in finally block.
		// Swallow any exception (e.g. Imperator running) — the finally block is what matters here.
		Record.Exception(() => InvokeWorldMethod("ExtractDynamicCoatsOfArms", config));
		
		// Verify backups are restored
		Assert.True(File.Exists(continueGamePath));
		Assert.True(File.Exists(dlcLoadPath));
		Assert.Equal(originalContinueContent, File.ReadAllText(continueGamePath));
		Assert.Equal(originalDlcContent, File.ReadAllText(dlcLoadPath));
		
		// Verify backup files are cleaned up
		Assert.False(File.Exists(continueGamePath + ".backup"));
		Assert.False(File.Exists(dlcLoadPath + ".backup"));
	}

	private object? InvokeWorldMethod(string methodName, params object[] args) {
		var method = typeof(World).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(method);
		return method!.Invoke(world, args);
	}

	/// <summary>
	/// Marks a file read-only using the appropriate mechanism for the current OS.
	/// On Windows this sets <see cref="FileAttributes.ReadOnly"/>; on macOS/Linux
	/// it removes the user-write bit via <see cref="UnixFileMode"/>.
	/// </summary>
	private static void SetFileReadOnly(string filePath) {
		if (OperatingSystem.IsWindows()) {
			File.SetAttributes(filePath, FileAttributes.ReadOnly);
		} else {
			var mode = File.GetUnixFileMode(filePath);
			File.SetUnixFileMode(filePath, mode & ~UnixFileMode.UserWrite);
		}
	}

	/// <summary>
	/// Returns <see langword="true"/> when the current user can write to the file.
	/// Uses <see cref="FileHelper.EnsureFileIsWritable"/> indirectly by checking
	/// whether the write bit is present rather than relying on
	/// <see cref="FileAttributes.ReadOnly"/> which has platform-dependent semantics.
	/// </summary>
	private static bool IsFileWritable(string filePath) {
		if (OperatingSystem.IsWindows()) {
			return !File.GetAttributes(filePath).HasFlag(FileAttributes.ReadOnly);
		}
		return File.GetUnixFileMode(filePath).HasFlag(UnixFileMode.UserWrite);
	}

	[Fact]
	public void OutputContinueGameJson_usesStagedSaveNameWhenStagedPathIsSet() {
		// Arrange: set the private _stagedMeltedSavePath field via reflection.
		var stagedSaveDir = Path.Combine(tempRoot, "ImperatorDocuments", "save games");
		Directory.CreateDirectory(stagedSaveDir);
		var stagedSavePath = Path.Combine(stagedSaveDir, "melted_save_abc123.rome");
		File.WriteAllText(stagedSavePath, string.Empty);

		typeof(World)
			.GetField("_stagedMeltedSavePath", BindingFlags.Instance | BindingFlags.NonPublic)!
			.SetValue(world, stagedSavePath);

		// Act
		var result = (bool)InvokeWorldMethod("OutputContinueGameJson", config)!;

		// Assert: title must be based on the staged save, not the original save game path.
		Assert.True(result);
		var continueGamePath = Path.Combine(config.ImperatorDocPath, "continue_game.json");
		Assert.Contains("\"title\":\t\"melted_save_abc123\"", File.ReadAllText(continueGamePath), StringComparison.Ordinal);
	}

	[Fact]
	public void StageCoaMeltedSave_copiesFileToSavesDir() {
		// Arrange: create a fake melted save in the temp working directory.
		const string meltedSavePath = "temp/melted_save.rome";
		Directory.CreateDirectory("temp");
		File.WriteAllText(meltedSavePath, "melted content");
		try {
			// Act
			var stagedPath = (string?)typeof(World)
				.GetMethod("StageCoaMeltedSave", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, [config]);

			// Assert
			Assert.NotNull(stagedPath);
			Assert.True(File.Exists(stagedPath));
			Assert.Equal("melted content", File.ReadAllText(stagedPath));
			Assert.StartsWith(Path.Combine(config.ImperatorDocPath, "save games"), stagedPath, StringComparison.Ordinal);
		} finally {
			if (File.Exists(meltedSavePath)) {
				File.Delete(meltedSavePath);
			}
		}
	}

	[Fact]
	public void StageCoaMeltedSave_appendsUniqueSuffixWhenFileAlreadyExists() {
		// Arrange: place a collision file at the default destination.
		const string meltedSavePath = "temp/melted_save.rome";
		Directory.CreateDirectory("temp");
		File.WriteAllText(meltedSavePath, "melted content");
		var savesDir = Path.Combine(config.ImperatorDocPath, "save games");
		Directory.CreateDirectory(savesDir);
		File.WriteAllText(Path.Combine(savesDir, "melted_save.rome"), "existing");
		try {
			// Act
			var stagedPath = (string?)typeof(World)
				.GetMethod("StageCoaMeltedSave", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, [config]);

			// Assert: a unique file is created, the original is untouched.
			Assert.NotNull(stagedPath);
			Assert.NotEqual(Path.Combine(savesDir, "melted_save.rome"), stagedPath);
			Assert.True(File.Exists(stagedPath));
			Assert.Equal("existing", File.ReadAllText(Path.Combine(savesDir, "melted_save.rome")));
		} finally {
			if (File.Exists(meltedSavePath)) {
				File.Delete(meltedSavePath);
			}
		}
	}

	[Fact]
	public void ExtractDynamicCoatsOfArms_removesStagedSaveAfterCompletion() {
		// Arrange: create a fake staged save and point the instance field at it.
		var savesDir = Path.Combine(config.ImperatorDocPath, "save games");
		Directory.CreateDirectory(savesDir);
		var stagedSavePath = Path.Combine(savesDir, "melted_save_test.rome");
		File.WriteAllText(stagedSavePath, string.Empty);

		typeof(World)
			.GetField("_stagedMeltedSavePath", BindingFlags.Instance | BindingFlags.NonPublic)!
			.SetValue(world, stagedSavePath);

		// Act: run extraction (may fail early for various reasons, but finally must always run).
		// The exception is swallowed here because we only care about cleanup.
		Record.Exception(() => InvokeWorldMethod("ExtractDynamicCoatsOfArms", config));

		// Assert: staged file is deleted and field is reset.
		Assert.False(File.Exists(stagedSavePath));
		var fieldValue = typeof(World)
			.GetField("_stagedMeltedSavePath", BindingFlags.Instance | BindingFlags.NonPublic)!
			.GetValue(world);
		Assert.Null(fieldValue);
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
