using AwesomeAssertions;
using commonItems;
using commonItems.Colors;
using commonItems.Mods;
using ImperatorToCK3.CK3.Characters;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.UnitTests.TestHelpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Titles;

[Collection("Sequential")]
[CollectionDefinition("Sequential", DisableParallelization = true)]
public class TitleTypeTests {
	private static readonly ColorFactory colorFactory = new();

	[Theory]
	[InlineData("b_nf_test", TitleTypeCollection.NobleFamilyId)]
	[InlineData("c_nf_yamato", TitleTypeCollection.NobleFamilyId)]
	[InlineData("d_nf_ampelas", TitleTypeCollection.NobleFamilyId)]
	[InlineData("k_nf_test", TitleTypeCollection.NobleFamilyId)]
	[InlineData("e_nf_test", TitleTypeCollection.NobleFamilyId)]
	[InlineData("h_nf_test", TitleTypeCollection.NobleFamilyId)]
	[InlineData("c_merchant_family", TitleTypeCollection.MerchantFamilyId)]
	[InlineData("k_mc_company", TitleTypeCollection.MercenaryCompanyId)]
	[InlineData("e_ho_order", TitleTypeCollection.HolyOrderId)]
	[InlineData("d_laamp_yoshitsune", TitleTypeCollection.LandlessAdventurerId)]
	[InlineData("k_nomad_horde", TitleTypeCollection.NomadId)]
	[InlineData("d_cd_ostia", TitleTypeCollection.CardinalId)]
	[InlineData("d_et_toledo", TitleTypeCollection.EcclesiasticalId)]
	[InlineData("k_republic_venice", TitleTypeCollection.RepublicId)]
	public void GetTypeForId_MapsVanillaPrefixesToRawTypeKeys(string titleId, string expectedType) {
		var types = new TitleTypeCollection();

		Assert.Equal(expectedType, types.GetTypeForId(titleId));
	}

	[Theory]
	[InlineData("")]
	[InlineData("c_paris")]
	[InlineData("d_latium")]
	[InlineData("h_china")]
	public void GetTypeForId_ReturnsDefaultStaticTypeForOrdinaryTitles(string titleId) {
		var types = new TitleTypeCollection();

		Assert.Equal(TitleTypeCollection.DefaultStaticId, types.GetTypeForId(titleId));
	}

	[Theory]
	[InlineData("x_c_paris", TitleTypeCollection.DefaultDynamicId)]
	[InlineData("x_d_latium", TitleTypeCollection.DefaultDynamicId)]
	[InlineData("x_c_nf_yamato", TitleTypeCollection.NobleFamilyId)]
	[InlineData("x_d_laamp_yoshitsune", TitleTypeCollection.LandlessAdventurerId)]
	[InlineData("x_k_nomad_horde", TitleTypeCollection.NomadId)]
	public void GetTypeForId_HandlesDynamicTitleIds(string titleId, string expectedType) {
		var types = new TitleTypeCollection();

		Assert.Equal(expectedType, types.GetTypeForId(titleId));
	}

	[Theory]
	[InlineData("c_nf", TitleTypeCollection.DefaultStaticId)]
	[InlineData("c_nf_", TitleTypeCollection.DefaultStaticId)]
	[InlineData("c_nfx_foo", TitleTypeCollection.DefaultStaticId)]
	[InlineData("c_foo_nf_bar", TitleTypeCollection.DefaultStaticId)]
	[InlineData("c_NF_foo", TitleTypeCollection.DefaultStaticId)]
	[InlineData("nf_foo", TitleTypeCollection.DefaultStaticId)]
	[InlineData("g_nf_foo", TitleTypeCollection.DefaultStaticId)]
	[InlineData("x_c_nf", TitleTypeCollection.DefaultDynamicId)]
	[InlineData("x_c_nfx_foo", TitleTypeCollection.DefaultDynamicId)]
	[InlineData("x_nf_foo", TitleTypeCollection.DefaultDynamicId)]
	public void GetTypeForId_RejectsInvalidPrefixSegments(string titleId, string expectedType) {
		var types = new TitleTypeCollection();

		Assert.Equal(expectedType, types.GetTypeForId(titleId));
	}

	[Fact]
	public void GetTypeForId_PrefersLongerPrefixesAndDeterministicTies() {
		var types = new TitleTypeCollection();
		types.Add(new TitleTypeDefinition("type_short", "alpha"));
		types.Add(new TitleTypeDefinition("type_long", "alpha_beta"));
		types.Add(new TitleTypeDefinition("type_b", "dup"));
		types.Add(new TitleTypeDefinition("type_a", "dup"));

		Assert.Equal("type_long", types.GetTypeForId("d_alpha_beta_gamma"));
		Assert.Equal("type_short", types.GetTypeForId("d_alpha_gamma"));
		Assert.Equal("type_a", types.GetTypeForId("d_dup_gamma"));
	}

	[Fact]
	public void PrefixIndex_IsUpdatedByCollectionMutations() {
		var types = new TitleTypeCollection();
		types.Add(new TitleTypeDefinition("type_short", "alpha"));
		Assert.Equal("type_short", types.GetTypeForId("d_alpha_gamma"));

		types.AddOrReplace(new TitleTypeDefinition("type_short", "omega"));
		Assert.Equal(TitleTypeCollection.DefaultStaticId, types.GetTypeForId("d_alpha_gamma"));
		Assert.Equal("type_short", types.GetTypeForId("d_omega_gamma"));

		Assert.True(types.TryAdd(new TitleTypeDefinition("type_try_add", "sigma")));
		Assert.Equal("type_try_add", types.GetTypeForId("d_sigma_gamma"));
		types.Remove("type_try_add");
		Assert.Equal(TitleTypeCollection.DefaultStaticId, types.GetTypeForId("d_sigma_gamma"));

		types.Add(new TitleTypeDefinition("type_remove_all", "rho"));
		Assert.Equal(1, types.RemoveAll(definition => definition.Id == "type_remove_all"));
		Assert.Equal(TitleTypeCollection.DefaultStaticId, types.GetTypeForId("d_rho_gamma"));

		types.Clear();
		Assert.Equal(TitleTypeCollection.DefaultStaticId, types.GetTypeForId("d_omega_gamma"));
	}

	[Fact]
	public void LoadTitles_LoadsTypeDefinitionsFromGameFilesBeforeParsingTitles() {
		var tempRoot = CreateTempModRoot(
			("common/title_types/00_title_types.txt", """
				title_type_noble_family = {
					prefix = nf
					properties = {
						landless = no
						noble_family = no
					}
				}
				title_type_custom_family = {
					prefix = cf
					landless = no
					noble_family = no
					definite_form = yes
					properties = {
						landless = yes
						noble_family = yes
					}
				}
				"""),
			("common/title_types/subdir/extra_title_types.txt", """
				title_type_nested_custom = {
					prefix = nc
					landless = yes
					noble_family = yes
				}
				"""),
			("common/landed_titles/00_landed_titles.txt", """
				c_nf_old = {}
				c_cf_new = {}
				c_nc_nested = {}
				c_plain = {}
				""")
		);

		try {
			var titles = new Title.LandedTitles();
			titles.LoadTitles(new ModFilesystem(tempRoot, Array.Empty<Mod>()), new TestCK3LocDB(), colorFactory);

			var overriddenNobleFamily = titles["c_nf_old"];
			Assert.Equal(TitleTypeCollection.NobleFamilyId, overriddenNobleFamily.Type);
			Assert.False(overriddenNobleFamily.Landless);
			Assert.Equal(false, overriddenNobleFamily.NobleFamily);

			// Properties nested in the "properties" block override top-level flags.
			var customFamily = titles["c_cf_new"];
			Assert.Equal("title_type_custom_family", customFamily.Type);
			Assert.True(customFamily.Landless);
			Assert.Equal(true, customFamily.NobleFamily);
			Assert.Same(customFamily, Assert.Single(titles.GetTitlesOfType("title_type_custom_family")));

			var nestedCustom = titles["c_nc_nested"];
			Assert.Equal("title_type_nested_custom", nestedCustom.Type);
			Assert.True(nestedCustom.Landless);
			Assert.Equal(true, nestedCustom.NobleFamily);
			Assert.Same(nestedCustom, Assert.Single(titles.GetTitlesOfType("title_type_nested_custom")));

			var plain = titles["c_plain"];
			Assert.Equal(TitleTypeCollection.DefaultStaticId, plain.Type);
			Assert.False(plain.Landless);
			Assert.Null(plain.NobleFamily);
		} finally {
			Directory.Delete(tempRoot, recursive: true);
		}
	}

	[Fact]
	public void LoadTitles_AcceptsDynamicTitleIdsAndAssignsDynamicTypes() {
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				x_c_plain = {}
				x_c_nf_yamato = {}
				x_d_laamp_nomad = {}
				"""),
			colorFactory
		);

		var plain = titles["x_c_plain"];
		Assert.Equal(TitleTypeCollection.DefaultDynamicId, plain.Type);
		Assert.Equal(TitleRank.county, plain.Rank);

		var nobleFamily = titles["x_c_nf_yamato"];
		Assert.Equal(TitleTypeCollection.NobleFamilyId, nobleFamily.Type);
		Assert.Equal(TitleRank.county, nobleFamily.Rank);
		Assert.True(nobleFamily.Landless);
		Assert.Equal(true, nobleFamily.NobleFamily);

		var landlessAdventurer = titles["x_d_laamp_nomad"];
		Assert.Equal(TitleTypeCollection.LandlessAdventurerId, landlessAdventurer.Type);
		Assert.Equal(TitleRank.duchy, landlessAdventurer.Rank);
		Assert.True(landlessAdventurer.Landless);
	}

	[Fact]
	public void Title_TypeFollowsIdPrefixAtConstruction() {
		var titles = new Title.LandedTitles();

		var ordinary = titles.Add("c_paris");
		var nobleFamily = titles.Add("d_nf_ampelas");
		var dynamicOrdinary = titles.Add("x_c_paris");
		var dynamicNobleFamily = titles.Add("x_c_nf_yamato");

		Assert.Equal(TitleTypeCollection.DefaultStaticId, ordinary.Type);
		Assert.Equal(TitleTypeCollection.NobleFamilyId, nobleFamily.Type);
		Assert.Equal(TitleTypeCollection.DefaultDynamicId, dynamicOrdinary.Type);
		Assert.Equal(TitleTypeCollection.NobleFamilyId, dynamicNobleFamily.Type);
	}

	[Fact]
	public void GetRankForId_StripsDynamicPrefix() {
		Assert.Equal(TitleRank.barony, Title.GetRankForId("x_b_barony"));
		Assert.Equal(TitleRank.county, Title.GetRankForId("x_c_county"));
		Assert.Equal(TitleRank.duchy, Title.GetRankForId("x_d_duchy"));
		Assert.Equal(TitleRank.kingdom, Title.GetRankForId("x_k_kingdom"));
		Assert.Equal(TitleRank.empire, Title.GetRankForId("x_e_empire"));
		Assert.Equal(TitleRank.hegemony, Title.GetRankForId("x_h_hegemony"));
	}

	[Theory]
	[InlineData("x_")]
	[InlineData("x_g_title")]
	public void GetRankForId_ThrowsForInvalidDynamicTitleIds(string titleId) {
		var exception = Assert.Throws<FormatException>(() => Title.GetRankForId(titleId));
		Assert.Equal($"Title {titleId}: unknown rank!", exception.Message);
	}

	[Fact]
	public void DeJureVassalsAndBelow_RecognizesDynamicTitlesByRank() {
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");
		var dynamicKingdom = titles.Add("x_k_kingdom");
		dynamicKingdom.DeJureLiege = empire;
		var dynamicCounty = titles.Add("x_c_county");
		dynamicCounty.DeJureLiege = dynamicKingdom;
		var duchy = titles.Add("d_duchy");
		duchy.DeJureLiege = empire;

		Assert.Equal(
			["d_duchy", "x_c_county", "x_k_kingdom"],
			empire.GetDeJureVassalsAndBelow().Keys.Order(StringComparer.Ordinal).ToArray()
		);
		Assert.Equal(
			["x_c_county", "x_k_kingdom"],
			empire.GetDeJureVassalsAndBelow("ck").Keys.Order(StringComparer.Ordinal).ToArray()
		);
	}

	[Fact]
	public void DeFactoVassalsAndBelow_RecognizesDynamicTitlesByRankAndIndexedTraversalMatches() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		var empire = titles.Add("e_empire");
		var dynamicKingdom = titles.Add("x_k_kingdom");
		dynamicKingdom.SetDeFactoLiege(empire, date);
		var dynamicCounty = titles.Add("x_c_county");
		dynamicCounty.SetDeFactoLiege(dynamicKingdom, date);
		var duchy = titles.Add("d_duchy");
		duchy.SetDeFactoLiege(empire, date);

		var expected = empire.GetDeFactoVassalsAndBelow(date, "ck");
		Assert.Equal(
			["x_c_county", "x_k_kingdom"],
			expected.Keys.Order(StringComparer.Ordinal).ToArray()
		);

		var index = titles.BuildDeFactoVassalsByLiegeId(date, out _);
		var actual = empire.GetDeFactoVassalsAndBelow("ck", index);
		Assert.Equal(expected.Keys, actual.Keys);
		Assert.All(expected, entry => Assert.Same(entry.Value, actual[entry.Key]));
	}

	[Fact]
	public void CleanUpHistory_HandlesDynamicLiegeTitleIdsByRank() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		var dynamicKingdom = titles.Add("x_k_dynamic_kingdom");
		var dynamicDuchy = titles.Add("x_d_dynamic_duchy");
		var county = titles.Add("c_county");
		var duchy = titles.Add("d_duchy");

		var characters = new CharacterCollection();
		Character AddHolder(string id) {
			var holder = new Character(id, id, new Date(400, 1, 1), characters);
			characters.Add(holder);
			return holder;
		}
		dynamicKingdom.SetHolder(AddHolder("king_holder"), date);
		dynamicDuchy.SetHolder(AddHolder("duchy_holder"), date);
		county.SetHolder(AddHolder("county_holder"), date);
		duchy.SetHolder(AddHolder("ordinary_duchy_holder"), date);

		// Higher-ranked dynamic liege should be kept; same-rank dynamic liege should be removed.
		county.History.AddFieldValue(date, "liege", "liege", "x_k_dynamic_kingdom");
		duchy.History.AddFieldValue(date, "liege", "liege", "x_d_dynamic_duchy");

		titles.CleanUpHistory(characters, date);

		Assert.Equal("x_k_dynamic_kingdom", county.GetLiegeId(date));
		Assert.Null(duchy.GetLiegeId(date));
	}

	[Fact]
	public void GetHolderIdsForAllTitlesExceptNobleFamilyTitles_UsesEffectiveTypeFlags() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				c_ordinary = {}
				c_nf_family = {}
				c_merchant_family = {}
				c_flag_family = { noble_family = yes }
				c_nf_override = { noble_family = no }
				"""),
			colorFactory
		);
		var characters = new CharacterCollection();
		Dictionary<string, Character> holders = [];
		foreach (string holderId in new[] { "ordinary", "nf", "merchant", "flag", "nf_override" }) {
			var holder = new Character(holderId, holderId, new Date(400, 1, 1), characters);
			characters.Add(holder);
			holders[holderId] = holder;
		}
		titles["c_ordinary"].SetHolder(holders["ordinary"], date);
		titles["c_nf_family"].SetHolder(holders["nf"], date);
		titles["c_merchant_family"].SetHolder(holders["merchant"], date);
		titles["c_flag_family"].SetHolder(holders["flag"], date);
		titles["c_nf_override"].SetHolder(holders["nf_override"], date);

		var holderIds = titles.GetHolderIdsForAllTitlesExceptNobleFamilyTitles(date);

		Assert.Equal(2, holderIds.Count);
		Assert.Contains("ordinary", holderIds);
		Assert.Contains("nf_override", holderIds);
		Assert.DoesNotContain("nf", holderIds);
		Assert.DoesNotContain("merchant", holderIds);
		Assert.DoesNotContain("flag", holderIds);
	}

	[Fact]
	public void RemoveInvalidLandlessTitles_UsesTypeDerivedLandlessAndNobleFamilyFlags() {
		var date = new Date(476, 1, 1);
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				c_real = {}
				c_nf_family = {}
				c_merchant_family = {}
				d_held_by_real_county_holder = {}
				d_held_by_family_county_holder = {}
				d_held_by_merchant_county_holder = {}
				d_laamp_landless = {}
				d_et_landless = {}
				d_laamp_override = { landless = no }
				d_plain_invalid = {}
				"""),
			colorFactory
		);
		var characters = new CharacterCollection();
		Character AddHolder(string id) {
			var holder = new Character(id, id, new Date(400, 1, 1), characters);
			characters.Add(holder);
			return holder;
		}
		var realHolder = AddHolder("real_holder");
		var familyHolder = AddHolder("family_holder");
		var merchantHolder = AddHolder("merchant_holder");
		var landlessHolder = AddHolder("landless_holder");
		var invalidHolder = AddHolder("invalid_holder");
		titles["c_real"].SetHolder(realHolder, date);
		titles["c_nf_family"].SetHolder(familyHolder, date);
		titles["c_merchant_family"].SetHolder(merchantHolder, date);
		titles["d_held_by_real_county_holder"].SetHolder(realHolder, date);
		titles["d_held_by_family_county_holder"].SetHolder(familyHolder, date);
		titles["d_held_by_merchant_county_holder"].SetHolder(merchantHolder, date);
		titles["d_laamp_landless"].SetHolder(landlessHolder, date);
		titles["d_et_landless"].SetHolder(landlessHolder, date);
		titles["d_laamp_override"].SetHolder(invalidHolder, date);
		titles["d_plain_invalid"].SetHolder(invalidHolder, date);

		titles.RemoveInvalidLandlessTitles(date);

		Assert.Equal(realHolder.Id, titles["d_held_by_real_county_holder"].GetHolderId(date));
		Assert.Equal("0", titles["d_held_by_family_county_holder"].GetHolderId(date));
		Assert.Equal("0", titles["d_held_by_merchant_county_holder"].GetHolderId(date));
		Assert.Equal(landlessHolder.Id, titles["d_laamp_landless"].GetHolderId(date));
		Assert.Equal(landlessHolder.Id, titles["d_et_landless"].GetHolderId(date));
		Assert.Equal("0", titles["d_laamp_override"].GetHolderId(date));
		Assert.Equal("0", titles["d_plain_invalid"].GetHolderId(date));
	}

	[Fact]
	public void LoadTitles_CapitalCleanupUsesEffectiveNobleFamilyAndTypeLandlessFlags() {
		var tempRoot = CreateTempModRoot(
			("common/landed_titles/00_landed_titles.txt", """
				c_holder = {}
				c_ordinary = { capital = c_holder }
				c_nf_family = { capital = c_holder }
				c_nf_override = {
					capital = c_holder
					noble_family = no
				}
				d_laamp_landless = {}
				d_plain = {}
				""")
		);

		try {
			var titles = new Title.LandedTitles();
			titles.LoadTitles(new ModFilesystem(tempRoot, Array.Empty<Mod>()), new TestCK3LocDB(), colorFactory);

			Assert.Null(titles["c_ordinary"].CapitalCountyId);
			Assert.Equal("c_holder", titles["c_nf_family"].CapitalCountyId);
			Assert.Null(titles["c_nf_override"].CapitalCountyId);
			Assert.Equal(TitleTypeCollection.NobleFamilyId, titles["c_nf_override"].Type);

			// Type-derived landless titles receive a placeholder capital during cleanup.
			Assert.Equal("c_holder", titles["d_laamp_landless"].CapitalCountyId);
			Assert.Null(titles["d_plain"].CapitalCountyId);
		} finally {
			Directory.Delete(tempRoot, recursive: true);
		}
	}

	[Fact]
	public void LoadTitles_UsesDynamicCountyAsPlaceholderCapitalWhenNoStaticCountyExists() {
		var tempRoot = CreateTempModRoot(
			("common/landed_titles/00_landed_titles.txt", """
				x_c_dynamic = {}
				d_laamp_landless = {}
				""")
		);

		try {
			var titles = new Title.LandedTitles();
			titles.LoadTitles(new ModFilesystem(tempRoot, Array.Empty<Mod>()), new TestCK3LocDB(), colorFactory);

			Assert.Equal("x_c_dynamic", titles["d_laamp_landless"].CapitalCountyId);
		} finally {
			Directory.Delete(tempRoot, recursive: true);
		}
	}

	[Fact]
	public void Title_ExplicitTypeOverridesInferredTypeAndIsRetained() {
		var titles = new Title.LandedTitles();

		var holyOrder = titles.Add("d_holy");
		holyOrder.LoadTitles(new BufferedReader("type = title_type_holy_order"), colorFactory);

		var prefixed = titles.Add("c_nf_yamato");
		prefixed.LoadTitles(new BufferedReader("type = title_type_republic"), colorFactory);

		var unknown = titles.Add("d_unknown");
		unknown.LoadTitles(new BufferedReader("type = custom_unknown_type"), colorFactory);

		Assert.Equal(TitleTypeCollection.HolyOrderId, holyOrder.Type);
		Assert.Equal(TitleTypeCollection.HolyOrderId, holyOrder.ExplicitType);
		Assert.True(holyOrder.Landless);

		Assert.Equal(TitleTypeCollection.RepublicId, prefixed.Type);
		Assert.Equal(TitleTypeCollection.RepublicId, prefixed.ExplicitType);
		Assert.False(prefixed.Landless);
		Assert.Null(prefixed.NobleFamily);

		Assert.Equal("custom_unknown_type", unknown.Type);
		Assert.Equal("custom_unknown_type", unknown.ExplicitType);
		Assert.False(unknown.Landless);
		Assert.Null(unknown.NobleFamily);
	}

	[Fact]
	public void Title_EffectiveFlagsComeFromTypeAndHonorExplicitOverrides() {
		var titles = new Title.LandedTitles();

		var nobleFamily = titles.Add("c_nf_yamato");
		var merchantFamily = titles.Add("c_merchant_family");
		var landlessAdventurer = titles.Add("d_laamp_yoshitsune");
		var ecclesiastical = titles.Add("d_et_toledo");
		var cardinal = titles.Add("d_cd_ostia");
		var ordinary = titles.Add("c_paris");

		Assert.True(nobleFamily.Landless);
		Assert.Equal(true, nobleFamily.NobleFamily);
		Assert.True(merchantFamily.Landless);
		Assert.Equal(true, merchantFamily.NobleFamily);
		Assert.True(landlessAdventurer.Landless);
		Assert.Null(landlessAdventurer.NobleFamily);
		Assert.True(ecclesiastical.Landless);
		Assert.Null(ecclesiastical.NobleFamily);
		Assert.True(cardinal.Landless);
		Assert.Null(cardinal.NobleFamily);
		Assert.False(ordinary.Landless);
		Assert.Null(ordinary.NobleFamily);

		var nobleFamilyWithExplicitNo = titles.Add("c_nf_explicit_no");
		nobleFamilyWithExplicitNo.LoadTitles(new BufferedReader("landless = no\nnoble_family = no"), colorFactory);
		Assert.False(nobleFamilyWithExplicitNo.Landless);
		Assert.Equal(false, nobleFamilyWithExplicitNo.NobleFamily);

		var ordinaryWithExplicitYes = titles.Add("c_ordinary_explicit_yes");
		ordinaryWithExplicitYes.LoadTitles(new BufferedReader("landless = yes\nnoble_family = yes"), colorFactory);
		Assert.True(ordinaryWithExplicitYes.Landless);
		Assert.Equal(true, ordinaryWithExplicitYes.NobleFamily);

		var typedWithExplicitNo = titles.Add("d_typed_explicit_no");
		typedWithExplicitNo.LoadTitles(
			new BufferedReader("type = title_type_noble_family\nlandless = no\nnoble_family = no"),
			colorFactory
		);
		Assert.Equal(TitleTypeCollection.NobleFamilyId, typedWithExplicitNo.Type);
		Assert.False(typedWithExplicitNo.Landless);
		Assert.Equal(false, typedWithExplicitNo.NobleFamily);
	}

	[Fact]
	public void CarveTitles_PreservesTypePrecedenceAndFlags() {
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				k_nf_base = {}
				k_base_explicit = { type = title_type_holy_order }
				k_base_plain = {}
				k_base_flag = { landless = yes }
				"""),
			colorFactory
		);

		Assert.Contains(titles["k_base_plain"], titles.DefaultStaticTitles);
		Assert.Contains(titles["k_base_explicit"], titles.HolyOrders);

		var overrides = new Title.LandedTitles();
		overrides.LoadTitles(
			new BufferedReader("""
				e_empire = {
					k_nf_base = {}
					k_base_explicit = {}
					k_base_plain = { type = title_type_landless_adventurer }
					k_base_flag = {}
					k_nf_new = {}
				}
				"""),
			colorFactory
		);

		titles.CarveTitles(overrides);

		var inferredNobleFamily = titles["k_nf_base"];
		Assert.Equal(TitleTypeCollection.NobleFamilyId, inferredNobleFamily.Type);
		Assert.True(inferredNobleFamily.Landless);
		Assert.Equal(true, inferredNobleFamily.NobleFamily);

		var baseExplicit = titles["k_base_explicit"];
		Assert.Equal(TitleTypeCollection.HolyOrderId, baseExplicit.Type);
		Assert.Equal(TitleTypeCollection.HolyOrderId, baseExplicit.ExplicitType);
		Assert.True(baseExplicit.Landless);

		var overrideExplicit = titles["k_base_plain"];
		Assert.Equal(TitleTypeCollection.LandlessAdventurerId, overrideExplicit.Type);
		Assert.Equal(TitleTypeCollection.LandlessAdventurerId, overrideExplicit.ExplicitType);
		Assert.True(overrideExplicit.Landless);
		Assert.DoesNotContain(overrideExplicit, titles.DefaultStaticTitles);

		var baseFlag = titles["k_base_flag"];
		Assert.Equal(TitleTypeCollection.DefaultStaticId, baseFlag.Type);
		Assert.True(baseFlag.Landless);

		var newNobleFamily = titles["k_nf_new"];
		Assert.Equal(TitleTypeCollection.NobleFamilyId, newNobleFamily.Type);

		Assert.Equal(
			["k_nf_base", "k_nf_new"],
			titles.NobleFamilies.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["k_base_explicit"],
			titles.HolyOrders.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["k_base_plain"],
			titles.LandlessAdventurers.Select(title => title.Id).ToArray()
		);
	}

	[Fact]
	public void CacheProperties_ReturnOnlyMatchingTitlesInCollectionOrder() {
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				c_paris = {}
				d_nf_ampelas = {}
				c_nf_yamato = {}
				k_merchant_family = {}
				d_laamp_yoshitsune = {}
				d_et_toledo = {}
				d_cd_ostia = {}
				d_holiest = { type = title_type_holy_order }
				d_mercenary = { type = title_type_mercenary_company }
				x_c_dynamic = {}
				x_d_laamp_nomad = {}
				"""),
			colorFactory
		);

		Assert.Equal(
			["d_mercenary"],
			titles.MercenaryCompanies.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["d_holiest"],
			titles.HolyOrders.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["d_laamp_yoshitsune", "x_d_laamp_nomad"],
			titles.LandlessAdventurers.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["d_et_toledo"],
			titles.EcclesiasticalTitles.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["d_cd_ostia"],
			titles.CardinalTitles.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["d_nf_ampelas", "c_nf_yamato"],
			titles.NobleFamilies.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["c_paris"],
			titles.DefaultStaticTitles.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["x_c_dynamic"],
			titles.DefaultDynamicTitles.Select(title => title.Id).ToArray()
		);
	}

	[Fact]
	public void Caches_AreReadOnlyAndInvalidatedOnCollectionMutations() {
		var titles = new Title.LandedTitles();
		var firstNobleFamily = titles.Add("c_nf_first");
		Assert.Same(firstNobleFamily, Assert.Single(titles.NobleFamilies));
		Assert.IsNotType<System.Collections.Generic.List<Title>>(titles.NobleFamilies);

		var secondNobleFamily = titles.Add("c_nf_second");
		Assert.Equal([firstNobleFamily, secondNobleFamily], titles.NobleFamilies);

		var otherTitles = new Title.LandedTitles();
		var addedNobleFamily = otherTitles.Add("c_nf_added");
		titles.Add(addedNobleFamily);
		Assert.Equal([firstNobleFamily, secondNobleFamily, addedNobleFamily], titles.NobleFamilies);

		titles.Remove(addedNobleFamily.Id);
		Assert.Equal([firstNobleFamily, secondNobleFamily], titles.NobleFamilies);

		var replacement = otherTitles.Add("c_nf_replacement");
		titles.AddOrReplace(replacement);
		Assert.Equal([firstNobleFamily, secondNobleFamily, replacement], titles.NobleFamilies);

		var tryAdded = otherTitles.Add("c_ordinary");
		Assert.True(titles.TryAdd(tryAdded));
		Assert.Contains(tryAdded, titles.DefaultStaticTitles);
		Assert.DoesNotContain(tryAdded, titles.NobleFamilies);

		Assert.Equal(1, titles.RemoveAll(title => title.Id == "c_ordinary"));
		Assert.DoesNotContain(titles.DefaultStaticTitles, title => title.Id == "c_ordinary");

		titles.Clear();
		Assert.Empty(titles.NobleFamilies);
		Assert.Empty(titles.DefaultStaticTitles);
	}

	[Fact]
	public void Caches_AreInvalidatedWhenParsingExplicitTypeOnExistingTitle() {
		var titles = new Title.LandedTitles();
		var title = titles.Add("d_title");
		Assert.Contains(title, titles.DefaultStaticTitles);
		Assert.Empty(titles.HolyOrders);

		title.LoadTitles(new BufferedReader("type = title_type_holy_order"), colorFactory);

		Assert.DoesNotContain(title, titles.DefaultStaticTitles);
		Assert.Same(title, Assert.Single(titles.HolyOrders));
	}

	[Fact]
	public void RankCacheProperties_ReturnOnlyMatchingTitlesInCollectionOrder() {
		var titles = new Title.LandedTitles();
		titles.LoadTitles(
			new BufferedReader("""
				b_barony = {}
				c_county = {}
				d_duchy = {}
				k_kingdom = {}
				e_empire = {}
				h_hegemony = {}
				x_c_dynamic_county = {}
				x_d_laamp_nomad = {}
				c_nf_family = {}
				"""),
			colorFactory
		);

		Assert.Equal(
			["b_barony"],
			titles.Baronies.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["c_county", "x_c_dynamic_county", "c_nf_family"],
			titles.Counties.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["d_duchy", "x_d_laamp_nomad"],
			titles.Duchies.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["k_kingdom"],
			titles.Kingdoms.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["e_empire"],
			titles.Empires.Select(title => title.Id).ToArray()
		);
		Assert.Equal(
			["h_hegemony"],
			titles.Hegemonies.Select(title => title.Id).ToArray()
		);
		Assert.Equal(titles.Counties.Select(title => title.Id), titles.GetTitlesOfRank(TitleRank.county).Select(title => title.Id));
	}

	[Fact]
	public void RankCache_ReturnsEmptyForRanksWithoutTitles() {
		var titles = new Title.LandedTitles();
		var county = titles.Add("c_county");

		Assert.Equal([county], titles.Counties);
		Assert.Empty(titles.Baronies);
		Assert.Empty(titles.Duchies);
		Assert.Empty(titles.Kingdoms);
		Assert.Empty(titles.Empires);
		Assert.Empty(titles.Hegemonies);
		Assert.Empty(titles.GetTitlesOfRank(TitleRank.empire));
	}

	[Fact]
	public void RankCaches_AreReadOnlyAndInvalidatedOnCollectionMutations() {
		var titles = new Title.LandedTitles();
		var firstCounty = titles.Add("c_first");
		Assert.Equal([firstCounty], titles.Counties);
		Assert.IsNotType<System.Collections.Generic.List<Title>>(titles.Counties);

		var secondCounty = titles.Add("c_second");
		Assert.Equal([firstCounty, secondCounty], titles.Counties);

		var otherTitles = new Title.LandedTitles();
		var addedCounty = otherTitles.Add("c_added");
		titles.Add(addedCounty);
		Assert.Equal([firstCounty, secondCounty, addedCounty], titles.Counties);

		titles.Remove(addedCounty.Id);
		Assert.Equal([firstCounty, secondCounty], titles.Counties);

		var replacement = otherTitles.Add("c_replacement");
		titles.AddOrReplace(replacement);
		Assert.Equal([firstCounty, secondCounty, replacement], titles.Counties);

		var tryAddedDuchy = otherTitles.Add("d_try_added");
		Assert.True(titles.TryAdd(tryAddedDuchy));
		Assert.Equal([tryAddedDuchy], titles.Duchies);
		Assert.Equal([firstCounty, secondCounty, replacement], titles.Counties);

		Assert.Equal(1, titles.RemoveAll(title => title.Id == "d_try_added"));
		Assert.Empty(titles.Duchies);

		titles.Clear();
		Assert.Empty(titles.Counties);
		Assert.Empty(titles.Baronies);
		Assert.Empty(titles.Duchies);
		Assert.Empty(titles.Kingdoms);
		Assert.Empty(titles.Empires);
		Assert.Empty(titles.Hegemonies);
	}

	[Fact]
	public void Caches_ReturnEmptyForUnknownAndEmptyTypesAndKeepTitleOrder() {
		var titles = new Title.LandedTitles();
		var first = titles.Add("c_nf_first");
		var second = titles.Add("c_nf_second");

		Assert.Equal([first, second], titles.GetTitlesOfType(TitleTypeCollection.NobleFamilyId));
		Assert.Empty(titles.GetTitlesOfType("unknown_type"));
		Assert.Empty(titles.GetTitlesOfType(""));
		Assert.Empty(titles.GetTitlesOfType("title_type_republic"));
	}

	private static string CreateTempModRoot(params (string RelativePath, string Contents)[] files) {
		var tempRoot = Path.Combine(
			Path.GetTempPath(),
			"ImperatorToCK3_UnitTests",
			"TitleTypeTests",
			Guid.NewGuid().ToString("N")
		);
		foreach (var (relativePath, contents) in files) {
			var path = Path.Combine(tempRoot, relativePath);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, contents);
		}
		return tempRoot;
	}
}
