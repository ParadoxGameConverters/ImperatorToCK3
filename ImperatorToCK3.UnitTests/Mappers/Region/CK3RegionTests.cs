using commonItems;
using commonItems.Colors;
using ImperatorToCK3.CK3.Titles;
using ImperatorToCK3.Mappers.Region;
using System.Linq;
using Xunit;

namespace ImperatorToCK3.UnitTests.Mappers.Region;

public class CK3RegionTests {
	private static readonly ColorFactory colorFactory = new();
	[Fact]
	public void BlankRegionLoadsWithNoRegionsNoDuchiesAndNoProvinces() {
		var reader = new BufferedReader(string.Empty);
		var region = CK3Region.Parse("region1", reader);

		Assert.Empty(region.Regions);
		Assert.Empty(region.Duchies);
		Assert.Empty(region.Provinces);
	}
	
	[Fact]
	public void KingdomCanBeLoaded() {
		var reader = new BufferedReader("kingdoms = { k_kingdom }");
		var region = CK3Region.Parse("region1", reader);
		Assert.Empty(region.Duchies); // not linked yet
		
		var titles = new Title.LandedTitles();
		var titlesReader = new BufferedReader(
			"""
			{
				k_kingdom = {
					d_duchy = { c_county = { b_barony = { province = 42 } } }
					d_duchy2 = { c_county2 = { b_barony2 = { province = 43 } }
				}
			}
			""");
		titles.LoadTitles(titlesReader, colorFactory);
		
		region.LinkRegions(
			regions: new(),
			kingdoms: titles.Where(t => t.Rank == TitleRank.kingdom).ToDictionary(t => t.Id, t => t),
			duchies: titles.Where(t => t.Rank == TitleRank.duchy).ToDictionary(t => t.Id, t => t),
			counties: titles.Where(t => t.Rank == TitleRank.county).ToDictionary(t => t.Id, t => t)
		);
		Assert.Collection(region.Duchies,
			item => Assert.Equal("d_duchy", item.Key),
			item => Assert.Equal("d_duchy2", item.Key)
		);
	}

	[Fact]
	public void DuchyCanBeLoaded() {
		var reader = new BufferedReader("duchies = { d_duchy }");
		var region = CK3Region.Parse("region1", reader);
		Assert.Empty(region.Duchies); // not linked yet

		var titles = new Title.LandedTitles();
		region.LinkDuchy(titles.Add("d_duchy"));
		Assert.Collection(region.Duchies,
			item => Assert.Equal("d_duchy", item.Key)
		);
	}

	[Fact]
	public void RegionCanBeLoaded() {
		var reader = new BufferedReader("regions = { sicily_region }");
		var region = CK3Region.Parse("region1", reader);
		Assert.Empty(region.Duchies); // not linked yet

		region.LinkRegion(new CK3Region("sicily_region"));
		Assert.Collection(region.Regions,
			item => Assert.Equal("sicily_region", item.Key)
		);
	}

	[Fact]
	public void MultipleKingdomsCanBeLoaded() {
		var reader = new BufferedReader("kingdoms = { k_rome k_greece k_egypt }");
		var region = CK3Region.Parse("region1", reader);
		Assert.Empty(region.Duchies); // not linked yet
		
		var titles = new Title.LandedTitles();
		var titlesReader = new BufferedReader(
			"""
			{
				k_rome = { d_duchy_rome = { c_county_rome = { b_barony_rome = { province = 41 } } } }
				k_greece = { d_duchy_greece = { c_county_greece = { b_barony_greece = { province = 42 } } } }
				k_egypt = { d_duchy_egypt = { c_county_egypt = { b_barony_egypt = { province = 43 } } } }
			}
			""");
		titles.LoadTitles(titlesReader, colorFactory);
		
		region.LinkRegions(
			regions: new(),
			kingdoms: titles.Where(t => t.Rank == TitleRank.kingdom).ToDictionary(t => t.Id, t => t),
			duchies: titles.Where(t => t.Rank == TitleRank.duchy).ToDictionary(t => t.Id, t => t),
			counties: titles.Where(t => t.Rank == TitleRank.county).ToDictionary(t => t.Id, t => t)
		);
		Assert.Collection(region.Duchies,
			item => Assert.Equal("d_duchy_rome", item.Key),
			item => Assert.Equal("d_duchy_greece", item.Key),
			item => Assert.Equal("d_duchy_egypt", item.Key)
		);
	}
	
	[Fact]
	public void MultipleDuchiesCanBeLoaded() {
		var reader = new BufferedReader("duchies = { d_ivrea d_athens d_oppo }");
		var region = CK3Region.Parse("region1", reader);
		Assert.Empty(region.Duchies); // not linked yet

		var titles = new Title.LandedTitles();
		region.LinkDuchy(titles.Add("d_ivrea"));
		region.LinkDuchy(titles.Add("d_athens"));
		region.LinkDuchy(titles.Add("d_oppo"));
		Assert.Equal(3, region.Duchies.Count);
	}

	[Fact]
	public void MultipleRegionsCanBeLoaded() {
		var reader = new BufferedReader(
			"regions = { sicily_region island_region new_region }");
		var region = CK3Region.Parse("region1", reader);

		Assert.Empty(region.Regions); // not linked yet

		region.LinkRegion(new CK3Region("sicily_region"));
		region.LinkRegion(new CK3Region("island_region"));
		region.LinkRegion(new CK3Region("new_region"));
		Assert.Equal(3, region.Regions.Count);
	}

	[Fact]
	public void RegionCanBeLinkedToDuchy() {
		var reader = new BufferedReader("duchies = { d_ivrea d_athens d_oppo }");
		var region = CK3Region.Parse("region1", reader);

		var titles = new Title.LandedTitles();
		var reader2 = new BufferedReader(
			"{ c_athens = { b_athens = { province = 79 } b_newbarony = { province = 56 } } }"
		);
		var duchy2 = titles.Add("d_athens");
		duchy2.LoadTitles(reader2, colorFactory);

		Assert.False(region.Duchies.ContainsKey("d_athens")); // not linked yet
		region.LinkDuchy(duchy2);
		Assert.NotNull(region.Duchies["d_athens"]);
	}

	[Fact]
	public void LinkedRegionCanLocateProvince() {
		var reader = new BufferedReader("duchies = { d_ivrea d_athens d_oppo }");
		var region = CK3Region.Parse("region1", reader);

		var titles = new Title.LandedTitles();
		var reader2 = new BufferedReader(
			"= { c_athens = { b_athens = { province = 79 } b_newbarony = { province = 56 } } }"
		);
		var duchy2 = titles.Add("d_athens");
		duchy2.LoadTitles(reader2, colorFactory);

		region.LinkDuchy(duchy2);

		Assert.True(region.ContainsProvince(79));
		Assert.True(region.ContainsProvince(56));
	}

	[Fact]
	public void LinkedRegionWillFailForProvinceMismatch() {
		var reader = new BufferedReader("duchies = { d_ivrea d_athens d_oppo }");
		var region = CK3Region.Parse("region1", reader);

		var titles = new Title.LandedTitles();
		var reader2 = new BufferedReader(
			"{ c_athens = { b_athens = { province = 79 } b_newbarony = { province = 56 } } }"
		);
		var duchy2 = titles.Add("d_athens");
		duchy2.LoadTitles(reader2, colorFactory);

		region.LinkDuchy(duchy2);

		Assert.False(region.ContainsProvince(7));
	}

	[Fact]
	public void ContainsProvinceFindsProvincesOfLinkedCounties() {
		var region = CK3Region.Parse("region1", new BufferedReader("counties = { c_athens }"));

		var titles = new Title.LandedTitles();
		var county = titles.Add("c_athens");
		county.LoadTitles(
			new BufferedReader("{ b_athens = { province = 79 } b_newbarony = { province = 56 } }"),
			colorFactory);
		region.LinkCounty(county);

		Assert.True(region.ContainsProvince(79));
		Assert.True(region.ContainsProvince(56));
		Assert.False(region.ContainsProvince(7));
	}

	[Fact]
	public void ContainsProvinceFindsDirectProvinces() {
		var region = CK3Region.Parse("region1", new BufferedReader("provinces = { 12 13 }"));

		Assert.True(region.ContainsProvince(12));
		Assert.True(region.ContainsProvince(13));
		Assert.False(region.ContainsProvince(14));
	}

	[Fact]
	public void ContainsProvinceFindsProvincesOfSubRegions() {
		var outerRegion = CK3Region.Parse("outer_region", new BufferedReader("regions = { inner_region }"));
		var innerRegion = CK3Region.Parse("inner_region", new BufferedReader("provinces = { 21 }"));
		outerRegion.LinkRegion(innerRegion);

		Assert.True(outerRegion.ContainsProvince(21));
		Assert.False(outerRegion.ContainsProvince(22));
	}

	[Fact]
	public void ContainsProvinceReflectsDuchiesLinkedAfterFirstQuery() {
		// The province membership is cached on first use, so linking a duchy afterwards must
		// invalidate it. Otherwise regions would keep answering with a stale province set.
		var region = CK3Region.Parse("region1", new BufferedReader("duchies = { d_athens }"));
		Assert.False(region.ContainsProvince(79));

		var titles = new Title.LandedTitles();
		var duchy = titles.Add("d_athens");
		duchy.LoadTitles(
			new BufferedReader("{ c_athens = { b_athens = { province = 79 } } }"),
			colorFactory);
		region.LinkDuchy(duchy);

		Assert.True(region.ContainsProvince(79));
	}

	[Fact]
	public void ContainsProvinceIgnoresLinkedTitlesThatAreNotDuchies() {
		// Region entries that resolve to a non-duchy title must not contribute provinces, which
		// matches DuchyContainsProvince returning false for any rank other than duchy.
		var region = CK3Region.Parse("region1", new BufferedReader("duchies = { k_kingdom }"));

		var titles = new Title.LandedTitles();
		var kingdom = titles.Add("k_kingdom");
		kingdom.LoadTitles(
			new BufferedReader("{ d_duchy = { c_county = { b_barony = { province = 42 } } } }"),
			colorFactory);
		region.LinkDuchy(kingdom);

		Assert.False(region.ContainsProvince(42));
	}

	[Fact]
	public void ContainsProvinceReflectsCountiesLinkedAfterFirstQuery() {
		var region = CK3Region.Parse("region1", new BufferedReader("counties = { c_athens }"));
		Assert.False(region.ContainsProvince(56));

		var titles = new Title.LandedTitles();
		var county = titles.Add("c_athens");
		county.LoadTitles(new BufferedReader("{ b_athens = { province = 56 } }"), colorFactory);
		region.LinkCounty(county);

		Assert.True(region.ContainsProvince(56));
	}
}