using commonItems;
using commonItems.Colors;
using commonItems.Mods;
using ImperatorToCK3.CommonUtils;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;

namespace ImperatorToCK3.Imperator.Countries;

internal sealed partial class Country {
	[GeneratedRegex("succession_law|monarchy_military_reforms|monarchy_maritime_laws|monarchy_economic_law|monarchy_citizen_law|monarchy_religious_laws|monarchy_legitimacy_laws|monarchy_contract_law|monarchy_divinity_statutes|jewish_monarchy_divinity_statutes|monarchy_subject_laws")]
	private static partial Regex MonarchyLawRegex();

	[GeneratedRegex("republic_military_recruitment_laws_rom|republic_election_reforms_rom|corruption_laws_rom|republican_mediterranean_laws_rom|republican_religious_laws_rom|republic_integration_laws_rom|republic_citizen_laws_rom|republican_land_reforms_rom|republic_military_recruitment_laws|republic_election_reforms|corruption_laws|republican_mediterranean_laws|republican_religious_laws|republic_integration_laws|republic_citizen_laws|republican_land_reforms")]
	private static partial Regex RepublicLawRegex();

	[GeneratedRegex("tribal_religious_law|tribal_currency_laws|tribal_centralization_law|tribal_authority_laws|tribal_autonomy_laws|tribal_domestic_laws|tribal_decentralized_laws|tribal_centralized_laws|tribal_super_decentralized_laws|tribal_super_centralized_laws")]
	private static partial Regex TribalLawRegex();

	private static readonly SortedSet<string> monarchyGovernments = new();
	private static readonly SortedSet<string> republicGovernments = new();
	private static readonly SortedSet<string> tribalGovernments = new();
	public static ConcurrentIgnoredKeywordsSet IgnoredTokens { get; } = new();

	private static void RegisterCountryKeywords(Parser parser, Country parsedCountry) {
		var colorFactory = new ColorFactory();
		
		parser.RegisterKeyword("tag", reader => parsedCountry.tag = reader.GetString());
		parser.RegisterKeyword("historical", reader => parsedCountry.HistoricalTag = reader.GetString());
		parser.RegisterKeyword("origin", reader => parsedCountry.parsedOriginCountryId = reader.GetULong());
		parser.RegisterKeyword("country_name", reader => parsedCountry.countryName = CountryName.Parse(reader));
		parser.RegisterKeyword("flag", reader => parsedCountry.Flag = reader.GetString());
		parser.RegisterKeyword("coat_of_arms", reader => parsedCountry.CoaData = CountryCoaData.Parse(reader));

		parser.RegisterKeyword("country_type", reader => SetCountryType(reader, parsedCountry));
		parser.RegisterKeyword("color", reader => parsedCountry.Color1 = colorFactory.GetColor(reader));
		parser.RegisterKeyword("color2", reader => parsedCountry.Color2 = colorFactory.GetColor(reader));
		parser.RegisterKeyword("color3", reader => parsedCountry.Color3 = colorFactory.GetColor(reader));
		parser.RegisterKeyword("currency_data", reader =>
			parsedCountry.Currencies = new CountryCurrencies(reader)
		);
		parser.RegisterKeyword("capital", reader => {
			var capitalProvId = reader.GetULong();
			if (capitalProvId > 0) {
				parsedCountry.CapitalProvinceId = capitalProvId;
			}
		});
		parser.RegisterKeyword("historical_regnal_numbers", reader => {
			parsedCountry.HistoricalRegnalNumbers = reader.GetAssignments()
				.GroupBy(a => a.Key)
				.ToFrozenDictionary(g => g.Key, g => int.Parse(g.Last().Value));
		});
		parser.RegisterKeyword("primary_culture", reader => parsedCountry.PrimaryCulture = string.Intern(reader.GetString()));
		parser.RegisterKeyword("religion", reader => parsedCountry.Religion = string.Intern(reader.GetString()));
		parser.RegisterKeyword("government_key", reader => SetGovernmentType(reader, parsedCountry));
		parser.RegisterKeyword("family", reader => parsedCountry.parsedFamilyIds.Add(reader.GetULong()));
		parser.RegisterKeyword("minor_family", reader => parsedCountry.parsedFamilyIds.Add(reader.GetULong()));
		parser.RegisterKeyword("variables", LoadCountryVariables(parsedCountry));
		parser.RegisterKeyword("monarch", reader => parsedCountry.monarchId = reader.GetULong());
		parser.RegisterKeyword("active_inventions", reader => {
			parsedCountry.inventionBooleans.AddRange(reader.GetInts().Select(i => i != 0));
		});
		parser.RegisterKeyword("mark_invention", ParserHelpers.IgnoreItem);
		parser.RegisterKeyword("ruler_term", reader => parsedCountry.RulerTerms.Add(RulerTerm.Parse(reader)));
		parser.RegisterRegex(MonarchyLawRegex(), reader =>
			parsedCountry.monarchyLaws.Add(string.Intern(reader.GetString())));
		parser.RegisterRegex(RepublicLawRegex(), reader =>
			parsedCountry.republicLaws.Add(string.Intern(reader.GetString())));
		parser.RegisterRegex(TribalLawRegex(), reader =>
			parsedCountry.tribalLaws.Add(string.Intern(reader.GetString())));
		parser.RegisterKeyword("total_power_base", reader => parsedCountry.TotalPowerBase = reader.GetFloat());
		parser.RegisterKeyword("non_loyal_power_base", reader => parsedCountry.NonLoyalPowerBase = reader.GetFloat());
		parser.RegisterKeyword("is_antagonist", ParserHelpers.IgnoreItem);
		parser.RegisterKeyword("has_senior_ally", ParserHelpers.IgnoreItem);
		parser.RegisterKeyword("cached_happiness_for_owned", ParserHelpers.IgnoreItem);
		parser.RegisterKeyword("cached_pop_count_for_owned", ParserHelpers.IgnoreItem);
		parser.RegisterRegex(CommonRegexes.Catchall, (reader, token) => {
			IgnoredTokens.Add(token);
			ParserHelpers.IgnoreItem(reader);
		});
	}

	private static SimpleDel LoadCountryVariables(Country parsedCountry) {
		return reader => {
			var variables = new HashSet<string>();
			var variablesParser = new Parser(implicitVariableHandling: false);
			variablesParser.RegisterKeyword("data", dataReader => {
				var blobParser = new Parser(implicitVariableHandling: false);
				blobParser.RegisterKeyword("flag", blobReader => variables.Add(string.Intern(blobReader.GetString())));
				blobParser.IgnoreUnregisteredItems();
				
				foreach (var blob in new BlobList(dataReader).Blobs) {
					var blobReader = new BufferedReader(blob);
					blobParser.ParseStream(blobReader);
				}
			});
			variablesParser.RegisterKeyword("list", ParserHelpers.IgnoreItem);
			variablesParser.IgnoreAndLogUnregisteredItems();
			variablesParser.ParseStream(reader);
			parsedCountry.Variables = variables.ToImmutableHashSet();
		};
	}

	private static void SetGovernmentType(BufferedReader reader, Country parsedCountry) {
		var governmentStr = string.Intern(reader.GetString());
		parsedCountry.Government = governmentStr;
		// set government type
		if (monarchyGovernments.Contains(governmentStr)) {
			parsedCountry.GovernmentType = GovernmentType.monarchy;
		} else if (republicGovernments.Contains(governmentStr)) {
			parsedCountry.GovernmentType = GovernmentType.republic;
		} else if (tribalGovernments.Contains(governmentStr)) {
			parsedCountry.GovernmentType = GovernmentType.tribal;
		}
	}

	private static void SetCountryType(BufferedReader reader, Country parsedCountry) {
		var countryTypeStr = reader.GetString();
		switch (countryTypeStr) {
			case "rebels":
				parsedCountry.CountryType = CountryType.rebels;
				break;
			case "pirates":
				parsedCountry.CountryType = CountryType.pirates;
				break;
			case "barbarians":
				parsedCountry.CountryType = CountryType.barbarians;
				break;
			case "mercenaries":
				parsedCountry.CountryType = CountryType.mercenaries;
				break;
			case "real":
				parsedCountry.CountryType = CountryType.real;
				break;
			default:
				Logger.Error($"Unrecognized country type: {countryTypeStr}, defaulting to real.");
				parsedCountry.CountryType = CountryType.real;
				break;
		}
	}

	public static Country Parse(BufferedReader reader, ulong countryId) {
		var newCountry = new Country(countryId);
		
		var parser = new Parser(implicitVariableHandling: false);
		RegisterCountryKeywords(parser, newCountry);
		parser.ParseStream(reader);
		
		return newCountry;
	}

	public static void LoadGovernments(ModFilesystem imperatorModFS) {
		Logger.Info("Loading Imperator governments...");
		string governmentType = "monarchy";

		var governmentParser = new Parser(implicitVariableHandling: true);
		governmentParser.RegisterKeyword("type", reader => governmentType = reader.GetString());
		governmentParser.RegisterRegex(CommonRegexes.Catchall, ParserHelpers.IgnoreItem);

		var fileParser = new Parser(implicitVariableHandling: true);
		fileParser.RegisterRegex(CommonRegexes.String, (reader, govName) => {
			governmentType = "monarchy"; // default, overridden by parsed type
			governmentParser.ParseStream(reader);

			switch (governmentType) {
				case "republic":
					AddRepublicGovernment(govName);
					break;
				case "monarchy":
					AddMonarchyGovernment(govName);
					break;
				case "tribal":
					AddTribalGovernment(govName);
					break;
				default:
					AddMonarchyGovernment(govName);
					break;
			}
		});
		fileParser.RegisterRegex(CommonRegexes.Catchall, ParserHelpers.IgnoreAndLogItem);
		fileParser.ParseGameFolder("common/governments", imperatorModFS, "txt", recursive: true);
		Logger.IncrementProgress();

		static void AddRepublicGovernment(string name) {
			republicGovernments.Add(name);
			monarchyGovernments.Remove(name);
			tribalGovernments.Remove(name);
		}
		static void AddMonarchyGovernment(string name) {
			republicGovernments.Remove(name);
			tribalGovernments.Remove(name);
			monarchyGovernments.Add(name);
		}
		static void AddTribalGovernment(string name) {
			republicGovernments.Remove(name);
			monarchyGovernments.Remove(name);
			tribalGovernments.Add(name);
		}
	}
}