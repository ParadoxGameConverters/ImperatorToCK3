using commonItems;
using commonItems.Colors;
using commonItems.Localization;
using commonItems.Mods;
using AwesomeAssertions;
using ImperatorToCK3.CK3.Cultures;
using ImperatorToCK3.CK3.Religions;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.CommonUtils.Map;
using ImperatorToCK3.Imperator.Characters;
using ImperatorToCK3.Imperator.Countries;
using ImperatorToCK3.Imperator.Geography;
using ImperatorToCK3.Imperator.Provinces;
using ImperatorToCK3.Mappers.CoA;
using ImperatorToCK3.Mappers.Culture;
using ImperatorToCK3.Mappers.Government;
using ImperatorToCK3.Mappers.Nickname;
using ImperatorToCK3.Mappers.Province;
using ImperatorToCK3.Mappers.Religion;
using ImperatorToCK3.Mappers.SuccessionLaw;
using ImperatorToCK3.Mappers.TagTitle;
using ImperatorToCK3.UnitTests.CK3.Characters;
using System.Linq;
using Xunit;
using CharacterCollection = ImperatorToCK3.CK3.Characters.CharacterCollection;
using ImperatorToCK3.Mappers.Region;
using ImperatorToCK3.UnitTests.TestHelpers;
using System;
using System.Collections.Generic;
using System.IO;

namespace ImperatorToCK3.UnitTests.CK3.Titles;

[Collection("Sequential")]
[CollectionDefinition("Sequential", DisableParallelization = true)]
public class TitleTests {
	private const string ImperatorRoot = "TestFiles/LandedTitlesTests/Imperator/game";
	private static readonly ModFilesystem irModFS = new(ImperatorRoot, Array.Empty<Mod>());
	private static readonly MapData irMapData = new(irModFS);
	private static readonly AreaCollection areas = new() {
		new Area("galatia_area", new BufferedReader(), new ProvinceCollection()),
		new Area("paphlagonia_area", new BufferedReader(), new ProvinceCollection())
	};
	private static readonly ImperatorRegionMapper irRegionMapper = new(areas, irMapData);
	
	static TitleTests() {
		irRegionMapper.LoadRegions(irModFS, new ColorFactory());
	}

	private class TitleBuilder {
		private Country country = new(0);
		private CountryCollection imperatorCountries = new();
		private LocDB locDB = new("english");
		private readonly Title.LandedTitles landedTitles = new();
		internal Title.LandedTitles LandedTitles => landedTitles;
		private ProvinceMapper provinceMapper = new();
		private CoaMapper coaMapper = new(irModFS);
		private TagTitleMapper tagTitleMapper = new(
			"TestFiles/configurables/title_map.txt", 
			"TestFiles/configurables/governorMappings.txt", 
			"TestFiles/configurables/country_rank_map.txt");
		private GovernmentMapper governmentMapper = new(ck3GovernmentIds: Array.Empty<string>());
		private SuccessionLawMapper successionLawMapper = new("TestFiles/configurables/succession_law_map.liquid", liquidVariables: new());
		private DefiniteFormMapper definiteFormMapper = new("TestFiles/configurables/definite_form_names.txt");

		private readonly ReligionMapper religionMapper;
		private readonly CultureMapper cultureMapper = new(irRegionMapper, new CK3RegionMapper(), new CultureCollection(new ColorFactory(), new PillarCollection(new ColorFactory(), []), []));
		private readonly NicknameMapper nicknameMapper = new("TestFiles/configurables/nickname_map.txt");
		private readonly Date ck3BookmarkDate = new(867, 1, 1);
		private readonly CharacterCollection characters = new();
		private readonly Configuration config = new();

		public TitleBuilder() {
			religionMapper = new(new ReligionCollection(landedTitles), irRegionMapper, new CK3RegionMapper());
		}

		public Title BuildFromTag() {
			return landedTitles.Add(
				country,
				dependency: null,
				imperatorCountries,
				locDB,
				new TestCK3LocDB(),
				provinceMapper,
				coaMapper,
				tagTitleMapper,
				governmentMapper,
				successionLawMapper,
				definiteFormMapper,
				religionMapper,
				cultureMapper,
				nicknameMapper,
				characters,
				ck3BookmarkDate,
				config,
				enabledCK3Dlcs: []
			);
		}
		public TitleBuilder WithCountry(Country country) {
			this.country = country;
			return this;
		}
		public TitleBuilder WithImperatorCountries(CountryCollection imperatorCountries) {
			this.imperatorCountries = imperatorCountries;
			return this;
		}
		public TitleBuilder WithLocDB(LocDB locDB) {
			this.locDB = locDB;
			return this;
		}
		public TitleBuilder WithProvinceMapper(ProvinceMapper provinceMapper) {
			this.provinceMapper = provinceMapper;
			return this;
		}
		public TitleBuilder WithCoatsOfArmsMapper(CoaMapper coaMapper) {
			this.coaMapper = coaMapper;
			return this;
		}
		public TitleBuilder WithTagTitleMapper(TagTitleMapper tagTitleMapper) {
			this.tagTitleMapper = tagTitleMapper;
			return this;
		}
		public TitleBuilder WithGovernmentMapper(GovernmentMapper governmentMapper) {
			this.governmentMapper = governmentMapper;
			return this;
		}
		public TitleBuilder WithSuccessionLawMapper(SuccessionLawMapper successionLawMapper) {
			this.successionLawMapper = successionLawMapper;
			return this;
		}
		public TitleBuilder WithDefiniteFormMapper(DefiniteFormMapper definiteFormMapper) {
			this.definiteFormMapper = definiteFormMapper;
			return this;
		}
	}

	private readonly TitleBuilder builder = new();
	private static readonly ColorFactory colorFactory = new();

	[Fact]
	public void TitlePrimitivesDefaultToBlank() {
		var reader = new BufferedReader(string.Empty);
		var landedTitles = new Title.LandedTitles();
		var title = landedTitles.Add("k_testtitle");
		title.LoadTitles(reader, colorFactory);

		Assert.False(title.HasDefiniteForm);
		Assert.False(title.Landless);
		Assert.Null(title.Color1);
		Assert.Null(title.CapitalCounty);
		Assert.Null(title.ProvinceId);
		Assert.False(title.PlayerCountry);
	}

	[Fact]
	public void TitlePrimitivesCanBeLoaded() {
		var reader = new BufferedReader(
			"definite_form = yes\n" +
			"landless = yes\n" +
			"color = { 23 23 23 }\n" +
			"capital = c_roma\n" +
			"province = 345\n" +
			"c_roma = {}"
		);

		var titles = new Title.LandedTitles();
		var title = titles.Add("k_testtitle");
		title.LoadTitles(reader, colorFactory);

		Assert.True(title.HasDefiniteForm);
		Assert.True(title.Landless);
		Assert.NotNull(title.Color1);
		Assert.Equal("rgb { 23 23 23 }", title.Color1.Value.OutputRgb());
		Assert.Equal((ulong)345, title.ProvinceId);

		Assert.NotNull(title.CapitalCounty);
		Assert.Equal("c_roma", title.CapitalCountyId);
	}

	[Fact]
	public void DisableRegnalNumbersEnumValueIsLoadedAsString() {
		var reader = new BufferedReader("disable_regnal_numbers = never");
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_testtitle");
		title.LoadTitles(reader, colorFactory);

		Assert.Equal("never", title.DisableRegnalNumbers);
	}

	[Fact]
	public void MembersDefaultToBlank() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_testtitle");

		Assert.Null(title.CoA);
		Assert.Null(title.CapitalCounty);
		Assert.Null(title.ImperatorCountry);
	}

	[Fact]
	public void HolderIdDefaultsTo0String() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_testtitle");

		Assert.Equal("0", title.GetHolderId(new Date(867, 1, 1)));
	}

	[Fact]
	public void CapitalBaronyDefaultsToNull() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_testtitle");

		Assert.Null(title.CapitalBaronyProvinceId);
	}

	[Fact]
	public void CountyCapitalBaronyIsOutputFirstAmongDeJureVassals() {
		// The first barony in a county block is the county capital in CK3, so it is the barony that has to
		// be output first. Its id is deliberately the last one alphabetically.
		var reader = new BufferedReader(
			"b_zzz_capital = { province = 1 }\n" +
			"b_aaa = { province = 2 }\n" +
			"b_mmm = { province = 3 }"
		);
		var titles = new Title.LandedTitles();
		var county = titles.Add("c_test");
		county.LoadTitles(reader, colorFactory);

		Assert.Equal((ulong)1, county.CapitalBaronyProvinceId);

		var outputIds = county.DeJureVassalsForOutput.Select(vassal => vassal.Id).ToArray();

		// Ordering by id alone would put b_aaa first, which would silently move the county capital.
		Assert.Equal(["b_zzz_capital", "b_aaa", "b_mmm"], outputIds);
	}

	[Fact]
	public void DeJureVassalsOfHigherTitlesAreStillOutputInIdOrder() {
		var reader = new BufferedReader(
			"c_zzz = {}\n" +
			"c_aaa = {}"
		);
		var titles = new Title.LandedTitles();
		var duchy = titles.Add("d_test");
		duchy.LoadTitles(reader, colorFactory);

		var outputIds = duchy.DeJureVassalsForOutput.Select(vassal => vassal.Id).ToArray();

		Assert.Equal(["c_aaa", "c_zzz"], outputIds);
	}

	[Fact]
	public void WarningIsLoggedWhenSettingDevelopmentLevelToBaronyTitle() {
		var titles = new Title.LandedTitles();
		var barony = titles.Add("b_barony");

		var output = new StringWriter();
		Console.SetOut(output);

		var date = new Date("100.1.1");
		barony.SetDevelopmentLevel(25, date);
		Assert.Contains("[WARN] Cannot set development level to a barony title b_barony!", output.ToString());
		Assert.Null(barony.GetDevelopmentLevel(date));
	}

	[Fact]
	public void DevelopmentLevelCanBeInherited() {
		var date = new Date(867, 1, 1);
		var titles = new Title.LandedTitles();
		var county = titles.Add("c_county");
		var duchy = titles.Add("d_duchy");
		county.DeJureLiege = duchy;
		var kingdom = titles.Add("k_kingdom");
		duchy.DeJureLiege = kingdom;
		var empire = titles.Add("e_empire");
		kingdom.DeJureLiege = empire;
		
		empire.SetDevelopmentLevel(10, date);
		Assert.Equal(10, county.GetOwnOrInheritedDevelopmentLevel(date));
		
		kingdom.SetDevelopmentLevel(8, date);
		Assert.Equal(8, county.GetOwnOrInheritedDevelopmentLevel(date));
		
		duchy.SetDevelopmentLevel(6, date);
		Assert.Equal(6, county.GetOwnOrInheritedDevelopmentLevel(date));
		
		county.SetDevelopmentLevel(4, date);
		Assert.Equal(4, county.GetOwnOrInheritedDevelopmentLevel(date));
		
		// Development level set for de jure liege at a later date overrides the county's previously set level.
		Date laterDate = date.ChangeByYears(1);
		empire.SetDevelopmentLevel(12, laterDate);
		Assert.Equal(12, county.GetOwnOrInheritedDevelopmentLevel(laterDate));
	}

	[Fact]
	public void InheritedDevelopmentCanBeNull() {
		var date = new Date(867, 1, 1);
		var titles = new Title.LandedTitles();
		var vassal = titles.Add("c_vassal");
		vassal.DeJureLiege = titles.Add("d_liege");

		Assert.Null(vassal.GetOwnOrInheritedDevelopmentLevel(date));
	}

	[Fact]
	public void DeJureVassalsAndBelowAreCorrectlyReturned() {
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");

		var kingdom1 = titles.Add("k_kingdom1");
		kingdom1.DeJureLiege = empire;

		var kingdom2 = titles.Add("k_kingdom2");
		kingdom2.DeJureLiege = empire;

		var duchy = titles.Add("d_duchy");
		duchy.DeJureLiege = kingdom2;

		var county = titles.Add("c_county");
		county.DeJureLiege = duchy;

		var vassals = empire.GetDeJureVassalsAndBelow();
		var sortedVassals = from entry in vassals orderby entry.Key select entry;
		Assert.Collection(sortedVassals,
			item1 => Assert.Equal("c_county", item1.Value.Id),
			item2 => Assert.Equal("d_duchy", item2.Value.Id),
			item3 => Assert.Equal("k_kingdom1", item3.Value.Id),
			item4 => Assert.Equal("k_kingdom2", item4.Value.Id)
		);
	}
	[Fact]
	public void DeJureVassalsAndBelowCanBeFilteredByRank() {
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");

		var kingdom1 = titles.Add("k_kingdom1");
		kingdom1.DeJureLiege = empire;

		var kingdom2 = titles.Add("k_kingdom2");
		kingdom2.DeJureLiege = empire;

		var duchy = titles.Add("d_duchy");
		duchy.DeJureLiege = kingdom2;

		var county = titles.Add("c_county");
		county.DeJureLiege = duchy;

		var vassals = empire.GetDeJureVassalsAndBelow(rankFilter: "ck");
		var sortedVassals = from entry in vassals orderby entry.Key select entry;
		Assert.Collection(sortedVassals,
			// only counties and kingdoms go through the filter
			item1 => Assert.Equal("c_county", item1.Value.Id),
			item2 => Assert.Equal("k_kingdom1", item2.Value.Id),
			item3 => Assert.Equal("k_kingdom2", item3.Value.Id)
		);
	}

	[Fact]
	public void GetDeJureVassalsAndBelowCanFilterEvenDirectVassals() {
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");

		var duchy = titles.Add("d_duchy");
		duchy.DeJureLiege = empire; // make duchy a direct de jure vassal of the empire

		Assert.Empty(empire.GetDeJureVassalsAndBelow("k"));
	}

	[Fact]
	public void DeFactoVassalsAndBelowAreCorrectlyReturned() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");

		var kingdom1 = titles.Add("k_kingdom1");
		kingdom1.SetDeFactoLiege(empire, date);

		var kingdom2 = titles.Add("k_kingdom2");
		kingdom2.SetDeFactoLiege(empire, date);

		var duchy = titles.Add("d_duchy");
		duchy.SetDeFactoLiege(kingdom2, date);

		var county = titles.Add("c_county");
		county.SetDeFactoLiege(duchy, date);

		var vassals = empire.GetDeFactoVassalsAndBelow(date);
		var sortedVassals = from entry in vassals orderby entry.Key select entry;
		Assert.Collection(sortedVassals,
			item1 => Assert.Equal("c_county", item1.Value.Id),
			item2 => Assert.Equal("d_duchy", item2.Value.Id),
			item3 => Assert.Equal("k_kingdom1", item3.Value.Id),
			item4 => Assert.Equal("k_kingdom2", item4.Value.Id)
		);
	}
	[Fact]
	public void DeFactoVassalsAndBelowCanBeFilteredByRank() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");

		var kingdom1 = titles.Add("k_kingdom1");
		kingdom1.SetDeFactoLiege(empire, date);

		var kingdom2 = titles.Add("k_kingdom2");
		kingdom2.SetDeFactoLiege(empire, date);

		var duchy = titles.Add("d_duchy");
		duchy.SetDeFactoLiege(kingdom2, date);

		var county = titles.Add("c_county");
		county.SetDeFactoLiege(duchy, date);

		var vassals = empire.GetDeFactoVassalsAndBelow(date, rankFilter: "ck");
		var sortedVassals = from entry in vassals orderby entry.Key select entry;
		Assert.Collection(sortedVassals,
			// only counties and kingdoms go through the filter
			item1 => Assert.Equal("c_county", item1.Value.Id),
			item2 => Assert.Equal("k_kingdom1", item2.Value.Id),
			item3 => Assert.Equal("k_kingdom2", item3.Value.Id)
		);
	}

	[Fact]
	public void IndexedDeFactoVassalTraversalMatchesCollectionScan() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");
		var kingdom1 = titles.Add("k_kingdom1");
		var kingdom2 = titles.Add("k_kingdom2");
		var duchy = titles.Add("d_duchy");
		var county1 = titles.Add("c_county1");
		var county2 = titles.Add("c_county2");
		var directCounty = titles.Add("c_direct");
		kingdom1.SetDeFactoLiege(empire, date);
		kingdom2.SetDeFactoLiege(empire, date);
		duchy.SetDeFactoLiege(kingdom2, date);
		county1.SetDeFactoLiege(duchy, date);
		county2.SetDeFactoLiege(duchy, date);
		directCounty.SetDeFactoLiege(empire, date);

		var index = titles.BuildDeFactoVassalsByLiegeId(date, out var titlesWithLiege);
		var expected = empire.GetDeFactoVassalsAndBelow(date, rankFilter: "ck");
		var actual = empire.GetDeFactoVassalsAndBelow("ck", index);

		Assert.Equal(expected.Keys, actual.Keys);
		Assert.All(expected, entry => Assert.Same(entry.Value, actual[entry.Key]));
		Assert.DoesNotContain(empire.Id, titlesWithLiege);
		Assert.Contains("k_kingdom1", titlesWithLiege);
		Assert.Contains("c_county1", titlesWithLiege);
	}

	[Fact]
	public void ExcessDevelopmentIsDistributedToVassalsFoundThroughDeFactoIndex() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader(
				"e_top = {} " +
				"d_mid = {} " +
				"c_high = { b_high = { province = 1 } } " +
				"c_low1 = { b_low1 = { province = 2 } } " +
				"c_low2 = { b_low2 = { province = 3 } }"
			),
			new ColorFactory()
		);
		var empire = titles["e_top"];
		var duchy = titles["d_mid"];
		var high = titles["c_high"];
		var low1 = titles["c_low1"];
		var low2 = titles["c_low2"];
		duchy.DeJureLiege = empire;
		high.DeJureLiege = duchy;
		low1.DeJureLiege = duchy;
		low2.DeJureLiege = duchy;
		duchy.SetDeFactoLiege(empire, date);
		high.SetDeFactoLiege(duchy, date);
		low1.SetDeFactoLiege(duchy, date);
		low2.SetDeFactoLiege(duchy, date);

		var characters = new CharacterCollection();
		var holder = new ImperatorToCK3.CK3.Characters.Character("holder", "Holder", new Date(800, 1, 1), characters);
		characters.Add(holder);
		empire.SetHolder(holder, date);

		var ck3Provinces = new ImperatorToCK3.CK3.Provinces.ProvinceCollection {
			new(1) { PrimaryImperatorProvince = new Province(1) { CivilizationValue = 20 } },
			new(2) { PrimaryImperatorProvince = new Province(2) { CivilizationValue = 5 } },
			new(3) { PrimaryImperatorProvince = new Province(3) { CivilizationValue = 5 } },
		};

		titles.ImportDevelopmentFromImperator(ck3Provinces, date, irCivilizationWorth: 10);

		Assert.Equal(100, high.GetDevelopmentLevel(date));
		Assert.Equal(100, low1.GetDevelopmentLevel(date));
		Assert.Equal(100, low2.GetDevelopmentLevel(date));
	}

	[Fact]
	public void RemoveInvalidLandlessTitles_RevokesAndRemovesOnlyEligibleTitles() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader(
				"c_county = { b_barony = { province = 1 } } " +
				"k_has_county = {} " +
				"d_no_county = {} " +
				"d_landless = { landless = yes } " +
				"d_generated = {}"
			),
			new ColorFactory()
		);
		var county = titles["c_county"];
		var hasCounty = titles["k_has_county"];
		var noCounty = titles["d_no_county"];
		var landless = titles["d_landless"];
		var generated = titles["d_generated"];
		typeof(Title).GetProperty(nameof(Title.IsCreatedFromImperator))!.SetValue(generated, true);

		var characters = new CharacterCollection();
		var countyHolder = new ImperatorToCK3.CK3.Characters.Character("county_holder", "County Holder", new Date(800, 1, 1), characters);
		var otherHolder = new ImperatorToCK3.CK3.Characters.Character("other_holder", "Other Holder", new Date(800, 1, 1), characters);
		var landlessHolder = new ImperatorToCK3.CK3.Characters.Character("landless_holder", "Landless Holder", new Date(800, 1, 1), characters);
		characters.Add(countyHolder);
		characters.Add(otherHolder);
		characters.Add(landlessHolder);
		county.SetHolder(countyHolder, date);
		hasCounty.SetHolder(countyHolder, date);
		noCounty.SetHolder(otherHolder, date);
		noCounty.SetGovernment("feudal_government", date);
		noCounty.SetDeFactoLiege(hasCounty, date);
		landless.SetHolder(landlessHolder, date);
		generated.SetHolder(otherHolder, date);

		titles.RemoveInvalidLandlessTitles(date);

		Assert.True(titles.ContainsKey(county.Id));
		Assert.True(titles.ContainsKey(hasCounty.Id));
		Assert.Equal("county_holder", hasCounty.GetHolderId(date));
		Assert.True(titles.ContainsKey(noCounty.Id));
		Assert.Equal("0", noCounty.GetHolderId(date));
		Assert.Null(noCounty.GetGovernment(date));
		Assert.Null(noCounty.GetDeFactoLiege(date));
		Assert.Single(noCounty.History.Fields["liege"].DateToEntriesDict);
		Assert.True(titles.ContainsKey(landless.Id));
		Assert.Equal("landless_holder", landless.GetHolderId(date));
		Assert.False(titles.ContainsKey(generated.Id));
	}

	[Fact]
	public void DeFactoLiegeChangeRemovesTitleFromVassalsOfPreviousLiege() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		var vassal = titles.Add("d_vassal");
		var oldLiege = titles.Add("k_old_liege");
		vassal.SetDeFactoLiege(oldLiege, date);
		Assert.Equal("k_old_liege", vassal.GetDeFactoLiege(date)!.Id);
		Assert.True(oldLiege.GetDeFactoVassals(date).ContainsKey("d_vassal"));

		var newLiege = titles.Add("k_new_liege");
		vassal.SetDeFactoLiege(newLiege, date);
		Assert.Equal("k_new_liege", vassal.GetDeFactoLiege(date)!.Id);
		Assert.False(oldLiege.GetDeFactoVassals(date).ContainsKey("d_vassal"));
		Assert.True(newLiege.GetDeFactoVassals(date).ContainsKey("d_vassal"));
	}

	[Fact]
	public void DeJureLiegeChangeRemovesTitleFromVassalsOfPreviousLiege() {
		var titles = new Title.LandedTitles();
		var vassal = titles.Add("d_vassal");
		var oldLiege = titles.Add("k_old_liege");
		vassal.DeJureLiege = oldLiege;
		Assert.Equal("k_old_liege", vassal.DeJureLiege.Id);
		Assert.True(oldLiege.DeJureVassals.ContainsKey("d_vassal"));

		var newLiege = titles.Add("k_new_liege");
		vassal.DeJureLiege = newLiege;
		Assert.Equal("k_new_liege", vassal.DeJureLiege.Id);
		Assert.False(oldLiege.DeJureVassals.ContainsKey("d_vassal"));
		Assert.True(newLiege.DeJureVassals.ContainsKey("d_vassal"));
	}

	[Fact]
	public void DuchyContainsProvinceReturnsFalseWhenTitleIsNotDuchy() {
		var titles = new Title.LandedTitles();
		var countyReader = new BufferedReader("b_barony = { province=1}");
		var county = titles.Add("c_county");
		county.LoadTitles(countyReader, colorFactory);
		Assert.False(county.DuchyContainsProvince(1));
	}
	[Fact]
	public void DuchyContainsProvinceCorrectlyReturnsTrue() {
		var titles = new Title.LandedTitles();
		var countyReader = new BufferedReader("b_barony = { province=1}");
		var county = titles.Add("c_county");
		county.LoadTitles(countyReader, colorFactory);
		var duchy = titles.Add("d_duchy");
		county.DeJureLiege = duchy;
		Assert.True(duchy.DuchyContainsProvince(1));
	}
	[Fact]
	public void DuchyContainsProvinceCorrectlyReturnsFalse() {
		var titles = new Title.LandedTitles();
		var countyReader = new BufferedReader("b_barony = { province=1}");
		var county = titles.Add("c_county");
		county.LoadTitles(countyReader, colorFactory);
		var duchy = titles.Add("d_duchy");
		county.DeJureLiege = duchy;
		Assert.False(duchy.DuchyContainsProvince(2)); // wrong id
	}

	[Fact]
	public void KingdomContainsProvinceWhenTitleIsNotKingdom() {
		var titles = new Title.LandedTitles();
		var countyReader = new BufferedReader("b_barony = { province=1}");
		var county = titles.Add("c_county");
		county.LoadTitles(countyReader, colorFactory);
		Assert.False(county.KingdomContainsProvince(1));
	}
	[Fact]
	public void KingdomContainsProvinceCorrectlyReturnsTrue() {
		var titles = new Title.LandedTitles();
		var countyReader = new BufferedReader("b_barony = { province=1}");
		var county = titles.Add("c_county");
		county.LoadTitles(countyReader, colorFactory);
		var duchy = titles.Add("d_duchy");
		county.DeJureLiege = duchy;
		var kingdom = titles.Add("k_kingdom");
		duchy.DeJureLiege = kingdom;
		Assert.True(kingdom.KingdomContainsProvince(1));
	}
	[Fact]
	public void KingdomContainsProvinceCorrectlyReturnsFalse() {
		var titles = new Title.LandedTitles();
		var countyReader = new BufferedReader("b_barony = { province=1}");
		var county = titles.Add("c_county");
		county.LoadTitles(countyReader, colorFactory);
		var duchy = titles.Add("d_duchy");
		county.DeJureLiege = duchy;
		var kingdom = titles.Add("k_kingdom");
		duchy.DeJureLiege = kingdom;
		Assert.False(kingdom.KingdomContainsProvince(2));
	}

	[Fact]
	public void TitleCanBeConstructedFromCountry() {
		var countryReader = new BufferedReader("tag = HRE");
		var country = Country.Parse(countryReader, 666);

		var title = builder
			.WithCountry(country)
			.BuildFromTag();
		Assert.Equal("d_IRTOCK3_HRE", title.Id);
		Assert.Equal(TitleTypeCollection.DefaultStaticId, title.Type);
		Assert.False(title.Landless);
		Assert.Contains(title, builder.LandedTitles.DefaultStaticTitles);
	}

	[Fact]
	public void GetRealmOfRankReturnsNullWhenNoHolder() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var county = titles.Add("c_county");
		Assert.Null(county.GetRealmOfRank(TitleRank.county, date));
	}

	[Fact]
	public void GetRealmOfRankCanReturnSameTitle() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var empire = titles.Add("e_empire");
		var kingdom = titles.Add("k_kingdom");
		var duchy = titles.Add("d_duchy");
		var county = titles.Add("c_county");
		var barony = titles.Add("b_barony");

		var impCharacter = new Character(1);
		var holder = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter)
			.Build();
		empire.SetHolder(holder, date);
		kingdom.SetHolder(holder, date);
		duchy.SetHolder(holder, date);
		county.SetHolder(holder, date);
		barony.SetHolder(holder, date);

		Assert.Equal("e_empire", empire.GetRealmOfRank(TitleRank.empire, date)!.Id);
		Assert.Equal("k_kingdom", kingdom.GetRealmOfRank(TitleRank.kingdom, date)!.Id);
		Assert.Equal("d_duchy", duchy.GetRealmOfRank(TitleRank.duchy, date)!.Id);
		Assert.Equal("c_county", county.GetRealmOfRank(TitleRank.county, date)!.Id);
		Assert.Equal("b_barony", barony.GetRealmOfRank(TitleRank.barony, date)!.Id);
	}

	[Fact]
	public void GetRealmOfRankReturnsNullWhenRankLowerThanTitle() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var empire = titles.Add("e_empire");
		var kingdom = titles.Add("k_kingdom");
		var duchy = titles.Add("d_duchy");
		var county = titles.Add("c_county");
		var barony = titles.Add("b_barony");

		var impCharacter = new Character(1);
		var holder = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter)
			.Build();
		empire.SetHolder(holder, date);
		kingdom.SetHolder(holder, date);
		duchy.SetHolder(holder, date);
		county.SetHolder(holder, date);
		barony.SetHolder(holder, date);

		Assert.Null(empire.GetRealmOfRank(TitleRank.kingdom, date));
		Assert.Null(kingdom.GetRealmOfRank(TitleRank.duchy, date));
		Assert.Null(duchy.GetRealmOfRank(TitleRank.county, date));
		Assert.Null(county.GetRealmOfRank(TitleRank.barony, date));
	}

	[Fact]
	public void GetRealmOfRankWorksWithGapsInHierarchy() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var empire = titles.Add("e_empire");
		var county = titles.Add("c_county");

		var impCharacter1 = new Character(1);
		var emperor = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter1)
			.Build();
		empire.SetHolder(emperor, date);

		var impCharacter2 = new Character(2);
		var count = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter2)
			.Build();
		county.SetHolder(count, date);

		county.SetDeFactoLiege(empire, date);

		Assert.Equal("e_empire", county.GetRealmOfRank(TitleRank.empire, date)!.Id);
		Assert.Null(county.GetRealmOfRank(TitleRank.kingdom, date));
		Assert.Null(county.GetRealmOfRank(TitleRank.duchy, date));
		Assert.Equal("c_county", county.GetRealmOfRank(TitleRank.county, date)!.Id);
	}

	[Fact]
	public void GetRealmOfRankReturnsNullOnNoRealm() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var county = titles.Add("c_county");

		var impCharacter = new Character(2);
		var count = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter)
			.Build();
		county.SetHolder(count, date);

		Assert.Null(county.GetRealmOfRank(TitleRank.duchy, date));
	}

	[Fact]
	public void GetRealmOfRankWorksWithMultipleLiegesInHierarchy() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var empire = titles.Add("e_empire");
		var kingdom = titles.Add("k_kingdom");
		var duchy = titles.Add("d_duchy");
		var county = titles.Add("c_county");
		var barony = titles.Add("b_barony");

		var impCharacter1 = new Character(1);
		var emperor = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter1)
			.Build();
		empire.SetHolder(emperor, date);

		var impCharacter2 = new Character(2);
		var king = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter2)
			.Build();
		kingdom.SetHolder(king, date);

		var impCharacter3 = new Character(3);
		var duke = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter3)
			.Build();
		duchy.SetHolder(duke, date);

		var impCharacter4 = new Character(4);
		var count = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter4)
			.Build();
		county.SetHolder(count, date);

		var impCharacter5 = new Character(5);
		var baron = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter5)
			.Build();
		barony.SetHolder(baron, date);

		barony.SetDeFactoLiege(county, date);
		county.SetDeFactoLiege(duchy, date);
		duchy.SetDeFactoLiege(kingdom, date);
		kingdom.SetDeFactoLiege(empire, date);

		Assert.Equal("e_empire", barony.GetRealmOfRank(TitleRank.empire, date)!.Id);
		Assert.Equal("k_kingdom", barony.GetRealmOfRank(TitleRank.kingdom, date)!.Id);
		Assert.Equal("d_duchy", barony.GetRealmOfRank(TitleRank.duchy, date)!.Id);
		Assert.Equal("c_county", barony.GetRealmOfRank(TitleRank.county, date)!.Id);
		Assert.Equal("b_barony", barony.GetRealmOfRank(TitleRank.barony, date)!.Id);
	}

	[Fact]
	public void GetRealmOfRankReturnsCorrectRealmForLowerTitlesOfRulers() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var empire = titles.Add("e_empire");
		var kingdom = titles.Add("k_kingdom");
		var county = titles.Add("c_county");

		var impCharacter1 = new Character(1);
		var emperor = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter1)
			.Build();
		empire.SetHolder(emperor, date);

		var impCharacter2 = new Character(2);
		var king = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter2)
			.Build();
		kingdom.SetHolder(king, date);
		kingdom.SetDeFactoLiege(empire, date);
		county.SetHolder(king, date); // county is a lower title of the king

		Assert.Equal("e_empire", county.GetRealmOfRank(TitleRank.empire, date)!.Id);
	}

	[Fact]
	public void GetRealmOfRankCanReturnHigherTitleOfSameRuler() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var kingdom = titles.Add("k_kingdom");
		var county = titles.Add("c_county");

		var impCharacter1 = new Character(2);
		var king = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(impCharacter1)
			.Build();
		kingdom.SetHolder(king, date);
		county.SetHolder(king, date); // county is a lower title of the king

		Assert.Equal("k_kingdom", county.GetRealmOfRank(TitleRank.kingdom, date)!.Id);
	}

	[Fact]
	public void GetRealmOfRankWithHolderIndexMatchesScanForHigherTitleOfSameRuler() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var kingdom = titles.Add("k_kingdom");
		var county = titles.Add("c_county");

		var king = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(new Character(2))
			.Build();
		kingdom.SetHolder(king, date);
		county.SetHolder(king, date);

		var index = titles.BuildTitlesByHolderIdIndex(date);

		Assert.Equal("k_kingdom", county.GetRealmOfRank(TitleRank.kingdom, date, index)!.Id);
	}

	[Fact]
	public void GetRealmOfRankWithHolderIndexPicksHighestRankLikeTheScan() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var empire = titles.Add("e_empire");
		var kingdom = titles.Add("k_kingdom");
		var county = titles.Add("c_county");

		var ruler = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(new Character(2))
			.Build();
		empire.SetHolder(ruler, date);
		kingdom.SetHolder(ruler, date);
		county.SetHolder(ruler, date);

		var index = titles.BuildTitlesByHolderIdIndex(date);

		// The highest title of the holder is the empire, so it is the one explored and the
		// empire is resolved through it.
		Assert.Equal("e_empire", county.GetRealmOfRank(TitleRank.empire, date)!.Id);
		Assert.Equal("e_empire", county.GetRealmOfRank(TitleRank.empire, date, index)!.Id);

		// The kingdom is not reachable, because only the highest title of the holder is explored.
		Assert.Null(county.GetRealmOfRank(TitleRank.kingdom, date));
		Assert.Null(county.GetRealmOfRank(TitleRank.kingdom, date, index));
	}

	[Fact]
	public void GetRealmOfRankWithHolderIndexResolvesTieLikeTheScan() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var firstKingdom = titles.Add("k_first");
		var secondKingdom = titles.Add("k_second");
		var county = titles.Add("c_county");

		var ruler = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(new Character(2))
			.Build();
		firstKingdom.SetHolder(ruler, date);
		secondKingdom.SetHolder(ruler, date);
		county.SetHolder(ruler, date);

		var index = titles.BuildTitlesByHolderIdIndex(date);

		// Both kingdoms have the same rank, so the first one in collection order wins.
		Assert.Equal("k_first", county.GetRealmOfRank(TitleRank.kingdom, date)!.Id);
		Assert.Equal("k_first", county.GetRealmOfRank(TitleRank.kingdom, date, index)!.Id);
	}

	[Fact]
	public void GetRealmOfRankWithHolderIndexReflectsTheIndexItWasGiven() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var kingdom = titles.Add("k_kingdom");
		var county = titles.Add("c_county");
		var ruler = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(new Character(2))
			.Build();
		county.SetHolder(ruler, date);

		// The index is built before the kingdom receives its holder, so it cannot see the kingdom.
		// Callers that reuse an index are responsible for building it for the state they query,
		// which is what the de jure setup does.
		var index = titles.BuildTitlesByHolderIdIndex(date);
		kingdom.SetHolder(ruler, date);

		Assert.Null(county.GetRealmOfRank(TitleRank.kingdom, date, index));
		Assert.Equal("k_kingdom", county.GetRealmOfRank(TitleRank.kingdom, date)!.Id);
	}

	[Fact]
	public void BuildTitlesByHolderIdIndexGroupsTitlesInCollectionOrderAndSkipsHolderlessOnes() {
		var titles = new Title.LandedTitles();
		var date = new Date(476, 1, 1);

		var county = titles.Add("c_county");
		var kingdom = titles.Add("k_kingdom");
		titles.Add("d_holderless");

		var ruler = new CK3CharacterTests.CK3CharacterBuilder()
			.WithImperatorCharacter(new Character(2))
			.Build();
		county.SetHolder(ruler, date);
		kingdom.SetHolder(ruler, date);

		var index = titles.BuildTitlesByHolderIdIndex(date);

		Assert.Single(index);
		Assert.True(index.ContainsKey(ruler.Id));
		Assert.Equal(new[] { "c_county", "k_kingdom" }, index[ruler.Id].Select(t => t.Id));
		Assert.DoesNotContain(index.Values.SelectMany(t => t), t => t.Id == "d_holderless");
	}

	[Fact]
	public void ExceptionIsThrownWhenRankCannotBeDetermined() {
		var e = Assert.Throws<FormatException>(() => new Title.LandedTitles().Add("g_title"));
		Assert.Contains("Title g_title: unknown rank!", e.ToString());
	}

	[Fact]
	public void GovernmentCanBeSet() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");

		var date = new Date(100, 1, 1);
		Assert.Null(title.GetGovernment(date));

		title.SetGovernment("new_government", date);
		Assert.Equal("new_government", title.GetGovernment(date));
	}

	[Fact]
	public void AllHolderIdsCanBeRetrieved() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("k_title");

		title.GetAllHolderIds().Should().BeEmpty();

		var birthDate = new Date(50, 1, 1);
		var characters = new CharacterCollection();
		var holder1 = new ImperatorToCK3.CK3.Characters.Character("1", "Bob", birthDate, characters);
		var holder2 = new ImperatorToCK3.CK3.Characters.Character("2", "Rob", birthDate, characters);
		title.SetHolder(holder1, "60.1.1");
		title.SetHolder(holder2, "70.1.1");

		title.GetAllHolderIds().Should().Equal(holder1.Id, holder2.Id);
	}

	[Fact]
	public void CountyProvinceIds_AreCachedAndInvalidatedOnDeJureVassalChange() {
		var titles = new Title.LandedTitles();
		var county = titles.Add("c_county");
		var barony1 = titles.Add("b_barony1");
		barony1.LoadTitles(new BufferedReader("province = 11"), colorFactory);
		var barony2 = titles.Add("b_barony2");
		barony2.LoadTitles(new BufferedReader("province = 22"), colorFactory);
		barony1.DeJureLiege = county;
		barony2.DeJureLiege = county;

		county.CountyProvinceIds.Should().BeEquivalentTo(new ulong[] { 11, 22 });

		// The cache is exposed read-only, never as a mutable list.
		Assert.IsNotType<List<ulong>>(county.CountyProvinceIds);

		// Moving a vassal away invalidates the cache.
		var otherCounty = titles.Add("c_other");
		barony2.DeJureLiege = otherCounty;

		county.CountyProvinceIds.Should().BeEquivalentTo(new ulong[] { 11 });
		otherCounty.CountyProvinceIds.Should().BeEquivalentTo(new ulong[] { 22 });
	}
}