using commonItems;
using commonItems.Serialization;
using ImperatorToCK3.CK3.Titles;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace ImperatorToCK3.Mappers.Region;

internal sealed class CK3Region(string name) {
	public string Name { get; } = name;
	private readonly HashSet<string> parsedRegionIds = [];
	public Dictionary<string, CK3Region> Regions { get; } = [];
	private readonly HashSet<string> parsedDuchyIds = [];
	private readonly HashSet<string> parsedKingdomIds = [];
	public Dictionary<string, Title> Duchies { get; } = [];
	private readonly HashSet<string> parsedCountyIds = [];
	public Dictionary<string, Title> Counties { get; } = [];
	public SortedSet<ulong> Provinces { get; } = [];
	private readonly List<KeyValuePair<string, StringOfItem>> attributes = [];

	public void LinkRegions(Dictionary<string, CK3Region> regions, Dictionary<string, Title> kingdoms, Dictionary<string, Title> duchies, Dictionary<string, Title> counties) {
		// regions
		foreach (var requiredRegionName in parsedRegionIds) {
			if (regions.TryGetValue(requiredRegionName, out var regionToLink)) {
				LinkRegion(regionToLink);
			} else {
				Logger.Warn($"Region's {Name} region {requiredRegionName} does not exist!");
			}
		}

		// kingdoms
		foreach (var requiredKingdomName in parsedKingdomIds) {
			// We can't just keep the kingdom because the converter changes the de jure kingdoms setup.
			// So get all the de jure vassals of the kingdom and link them instead.
			if (kingdoms.TryGetValue(requiredKingdomName, out var kingdom)) {
				foreach (var deJureVassal in kingdom.DeJureVassals) {
					if (deJureVassal.Rank == TitleRank.duchy) {
						LinkDuchy(deJureVassal);
					} else if (deJureVassal.Rank == TitleRank.county) {
						LinkCounty(deJureVassal);
					} else if (deJureVassal is {Rank: TitleRank.barony, ProvinceId: not null}) {
						Provinces.Add(deJureVassal.ProvinceId.Value);
					}
				}
			} else {
				Logger.Warn($"Region's {Name} kingdom {requiredKingdomName} does not exist!");
			}
		}

		// duchies
		foreach (var requiredDuchyName in parsedDuchyIds) {
			if (duchies.TryGetValue(requiredDuchyName, out var duchyToLink)) {
				LinkDuchy(duchyToLink);
			} else {
				Logger.Warn($"Region's {Name} duchy {requiredDuchyName} does not exist!");
			}
		}

		// counties
		foreach (var requiredCountyName in parsedCountyIds) {
			if (counties.TryGetValue(requiredCountyName, out var countyToLink)) {
				LinkCounty(countyToLink);
			} else {
				Logger.Warn($"Region's {Name} county {requiredCountyName} does not exist!");
			}
		}
	}
	public void LinkRegion(CK3Region region) {
		Regions[region.Name] = region;
		InvalidateCachedProvinces();
	}
	public void LinkDuchy(Title theDuchy) {
		Duchies[theDuchy.Id] = theDuchy;
		InvalidateCachedProvinces();
	}
	public void LinkCounty(Title theCounty) {
		Counties[theCounty.Id] = theCounty;
		InvalidateCachedProvinces();
	}

	// ContainsProvince is queried once per province per region, and a miss used to walk the whole
	// region tree plus every linked duchy and county. The membership set is built once instead, so a
	// query is a single hash lookup.
	//
	// The set depends on the sub-regions and on the duchy to county links of the linked titles. Those
	// links are fixed once titles are loaded, which is why invalidating on Link* is enough: the de
	// jure setup later moves titles between their lieges, but never changes a duchy's counties or a
	// county's baronies.
	private HashSet<ulong>? cachedProvinces;

	// ContainsProvince is also called from the parallel character import (through
	// CultureMappingRule), so the cache is published atomically: without it several threads would
	// build the set at once and the HashSet could become visible before it is fully built.
	public bool ContainsProvince(ulong provinceId) {
		var provinces = cachedProvinces;
		if (provinces is null) {
			var builtProvinces = CollectProvinces();
			var winner = Interlocked.CompareExchange(ref cachedProvinces, builtProvinces, null);
			provinces = winner ?? builtProvinces;
		}

		return provinces.Contains(provinceId);
	}

	private void InvalidateCachedProvinces() {
		Interlocked.Exchange(ref cachedProvinces, null);
	}

	private HashSet<ulong> CollectProvinces() {
		var provinces = new HashSet<ulong>();
		AddProvincesTo(provinces);
		return provinces;
	}

	private void AddProvincesTo(HashSet<ulong> provinces) {
		foreach (var region in Regions.Values) {
			region.AddProvincesTo(provinces);
		}
		foreach (var duchy in Duchies.Values) {
			if (duchy.Rank != TitleRank.duchy) {
				continue;
			}
			foreach (var vassal in duchy.DeJureVassals) {
				if (vassal.Rank == TitleRank.county) {
					provinces.UnionWith(vassal.CountyProvinceIds);
				}
			}
		}
		foreach (var county in Counties.Values) {
			provinces.UnionWith(county.CountyProvinceIds);
		}
		provinces.UnionWith(Provinces);
	}

	private static readonly Parser parser = new(implicitVariableHandling: true);
	private static CK3Region regionToReturn = new(string.Empty);
	static CK3Region() {
		parser.RegisterKeyword("regions", reader => {
			foreach (var id in reader.GetStrings()) {
				regionToReturn.parsedRegionIds.Add(id);
			}
		});
		parser.RegisterKeyword("kingdoms", reader => {
			foreach (var id in reader.GetStrings()) {
				regionToReturn.parsedKingdomIds.Add(id);
			}
		});
		parser.RegisterKeyword("duchies", reader => {
			foreach (var id in reader.GetStrings()) {
				regionToReturn.parsedDuchyIds.Add(id);
			}
		});
		parser.RegisterKeyword("counties", reader => {
			foreach (var id in reader.GetStrings()) {
				regionToReturn.parsedCountyIds.Add(id);
			}
		});
		parser.RegisterKeyword("provinces", reader => {
			foreach (var id in reader.GetULongs()) {
				regionToReturn.Provinces.Add(id);
			}
		});
		parser.RegisterRegex(CommonRegexes.String, (reader, keyword) => {
			regionToReturn.attributes.Add(new KeyValuePair<string, StringOfItem>(keyword, reader.GetStringOfItem()));
		});
	}
	public static CK3Region Parse(string name, BufferedReader reader) {
		regionToReturn = new CK3Region(name);
		parser.ParseStream(reader);
		return regionToReturn;
	}

	public override string ToString() {
		var sb = new StringBuilder();
		sb.Append(Name).AppendLine(" = {");
		if (Regions.Count > 0) {
			sb.Append("\tregions = { ");
			foreach (string regionId in Regions.Keys) {
				sb.Append(regionId).Append(' ');
			}
			sb.AppendLine("}");
		}

		if (Duchies.Count > 0) {
			sb.Append("\tduchies = { ");
			foreach (var duchyId in Duchies.Values) {
				sb.Append(duchyId).Append(' ');
			}
			sb.AppendLine("}");
		}

		if (Counties.Count > 0) {
			sb.Append("\tcounties = { ");
			foreach (var countyId in Counties.Values) {
				sb.Append(countyId).Append(' ');
			}
			sb.AppendLine("}");
		}

		if (Provinces.Count > 0) {
			sb.Append("\tprovinces = { ");
			foreach (var provinceId in Provinces) {
				sb.Append(provinceId).Append(' ');
			}
			sb.AppendLine("}");
		}

		if (attributes.Count > 0) {
			sb.AppendLine(PDXSerializer.Serialize(attributes, indent: "\t", withBraces: false));
		}

		sb.Append('}');
		return sb.ToString();
	}
}