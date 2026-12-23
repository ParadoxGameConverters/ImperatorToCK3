using commonItems;
using commonItems.Colors;
using ImperatorToCK3.CK3;
using ImperatorToCK3.CK3.Characters;
using ImperatorToCK3.CK3.Cultures;
using ImperatorToCK3.CK3.Provinces;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.Imperator.Countries;
using ImperatorToCK3.Imperator.Diplomacy;
using ImperatorToCK3.Imperator.Jobs;
using ImperatorToCK3.Mappers.Province;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3;

[Collection("Sequential")]
public class WorldTitleTypeTests {
	private static readonly ColorFactory colorFactory = new();

	[Fact]
	public void OverwriteCountiesHistorySkipsCountiesThatAreNobleFamiliesOrLandlessByType() {
		var conversionDate = new Date(867, 1, 1);
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				c_ordinary = { b_ordinary = { province = 1 } }
				c_nf_family = { b_nf_family = { province = 2 } }
				c_merchant_family = { b_merchant_family = { province = 3 } }
				c_et_landless = { b_et_landless = { province = 4 } }
				"""),
			colorFactory
		);

		var provinces = new ProvinceCollection();
		foreach (ulong provinceId in new ulong[] { 1, 2, 3, 4 }) {
			provinces.Add(new Province(provinceId) {
				PrimaryImperatorProvince = new ImperatorToCK3.Imperator.Provinces.Province(provinceId)
			});
		}

		var characters = new CharacterCollection();
		var oldHolder = new Character("old_holder", "Old", new Date(800, 1, 1), characters);
		characters.Add(oldHolder);
		foreach (var county in titles.Counties) {
			county.SetHolder(oldHolder, conversionDate);
		}

		var world = CreateUninitializedWorld(titles, provinces, characters);
		var method = typeof(World).GetMethod("OverwriteCountiesHistory", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(method);
		method.Invoke(world, [
			new CountryCollection(),
			new List<Governorship>(),
			new List<KeyValuePair<Country, Dependency?>>(),
			new List<Governorship>(),
			new ImperatorToCK3.Imperator.Characters.CharacterCollection(),
			new ImperatorToCK3.Imperator.Provinces.ProvinceCollection(),
			conversionDate
		]);

		// The ordinary county has its history overwritten, while type-derived family/landless counties are left alone.
		Assert.Equal("0", titles["c_ordinary"].GetHolderId(conversionDate));
		Assert.Equal(oldHolder.Id, titles["c_nf_family"].GetHolderId(conversionDate));
		Assert.Equal(oldHolder.Id, titles["c_merchant_family"].GetHolderId(conversionDate));
		Assert.Equal(oldHolder.Id, titles["c_et_landless"].GetHolderId(conversionDate));
	}

	[Fact]
	public void GenerateFillerHoldersForUnownedLandsSkipsCountiesThatAreNobleFamiliesOrLandlessByType() {
		var bookmarkDate = new Date(867, 1, 1);
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				c_ordinary = {}
				c_nf_family = {}
				c_merchant_family = {}
				c_et_landless = {}
				"""),
			colorFactory
		);

		var characters = new CharacterCollection();
		var cultures = CreateCultureCollectionWithNames("test_culture");
		var religions = CreateReligionCollectionWithFaith(titles);
		var world = CreateUninitializedWorld(titles, new ProvinceCollection(), characters);
		SetField(world, "Cultures", cultures);
		SetField(world, "Religions", religions);
		var provinceMapperField = typeof(World).GetField("provinceMapper", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(provinceMapperField);
		provinceMapperField.SetValue(world, new ProvinceMapper());

		var method = typeof(World).GetMethod("GenerateFillerHoldersForUnownedLands", BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(method);
		method.Invoke(world, [
			new ImperatorToCK3.Imperator.Provinces.ProvinceCollection(),
			cultures,
			new Configuration { CK3BookmarkDate = bookmarkDate, FillerDukes = false }
		]);

		// Only the ordinary county receives a generated filler holder.
		const string ordinaryFillerHolderId = "IRToCK3_c_ordinary_holder";
		Assert.Equal(ordinaryFillerHolderId, titles["c_ordinary"].GetHolderId(bookmarkDate));
		Assert.True(characters.ContainsKey(ordinaryFillerHolderId));
		Assert.Equal("0", titles["c_nf_family"].GetHolderId(bookmarkDate));
		Assert.Equal("0", titles["c_merchant_family"].GetHolderId(bookmarkDate));
		Assert.Equal("0", titles["c_et_landless"].GetHolderId(bookmarkDate));
		Assert.False(characters.ContainsKey("IRToCK3_c_nf_family_holder"));
		Assert.False(characters.ContainsKey("IRToCK3_c_merchant_family_holder"));
		Assert.False(characters.ContainsKey("IRToCK3_c_et_landless_holder"));
	}

	private static World CreateUninitializedWorld(
		Title.LandedTitles titles,
		ProvinceCollection provinces,
		CharacterCollection characters
	) {
		var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
		SetField(world, "LandedTitles", titles);
		SetField(world, "Provinces", provinces);
		SetField(world, "Characters", characters);
		return world;
	}

	private static void SetField(World world, string propertyName, object value) {
		var type = typeof(World);
		var field = type.GetField($"<{propertyName}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
			?? type.GetField(propertyName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
		Assert.NotNull(field);
		field.SetValue(world, value);
	}

	private static CultureCollection CreateCultureCollectionWithNames(string cultureId) {
		var ck3ModFlags = new OrderedDictionary<string, bool>();
		var pillars = new PillarCollection(colorFactory, ck3ModFlags);
		var heritage = new Pillar("heritage_test", new PillarData { Type = "heritage" });
		pillars.AddOrReplace(heritage);

		var cultures = new CultureCollection(colorFactory, pillars, ck3ModFlags);
		var nameList = new NameList($"{cultureId}_namelist", new BufferedReader("male_names = { Bob } female_names = { Alice }"));
		var cultureData = new CultureData {
			Color = new Color(1, 2, 3),
			Heritage = heritage,
			NameLists = { nameList }
		};
		cultures.AddOrReplace(new Culture(cultureId, cultureData));
		return cultures;
	}

	private static ReligionCollection CreateReligionCollectionWithFaith(Title.LandedTitles titles) {
		var religions = new ReligionCollection(titles);
		var religion = new Religion("test_religion", new BufferedReader("{}"), religions);
		religions.AddOrReplace(religion);
		var faith = new Faith("test_faith", new FaithData { ReligionId = "test_religion" }, religion);
		religion.Faiths.AddOrReplace(faith);
		return religions;
	}
}
