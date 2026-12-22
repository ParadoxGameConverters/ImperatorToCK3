using commonItems;
using commonItems.Mods;
using ImperatorToCK3.Imperator.Countries;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace ImperatorToCK3.Mappers.CoA;

internal sealed class CoaMapper {
	public CoaMapper() { }
	public CoaMapper(ModFilesystem modFS) {
		Logger.Info("Parsing CoAs...");
		var parser = new Parser(implicitVariableHandling: false);
		RegisterKeys(parser);
		const string coasPath = "common/coat_of_arms/coat_of_arms";
		parser.ParseGameFolder(coasPath, modFS, "txt", recursive: true);

		Logger.Info($"Loaded {coasMap.Count} coats of arms.");

		Logger.IncrementProgress();

		try {
			dynamicGenerator = new DynamicCoaGenerator(modFS);
		} catch (Exception ex) {
			Logger.Warn($"Failed to load dynamic CoA generation data: {ex.Message}");
			Logger.Debug(ex.ToString());
		}
	}

	private DynamicCoaGenerator? dynamicGenerator;

	internal bool HasDynamicGenerator => dynamicGenerator?.HasTemplates == true;

	internal void GenerateCoaForCountry(Country country, string? cultureGroup = null) {
		if (country.CoaData is null || string.IsNullOrEmpty(country.Flag)) {
			return;
		}
		if (coasMap.ContainsKey(country.Flag) || generatedCoas.ContainsKey(country.Flag)) {
			return; // static definitions take precedence; generate each flag once
		}
		if (dynamicGenerator is null) {
			Logger.Warn($"Cannot generate dynamic CoA for {country.Tag}: dynamic CoA data is unavailable.");
			return;
		}

		var context = new CoaGenerationContext {
			CultureGroup = cultureGroup,
			PrimaryCulture = country.PrimaryCulture,
			Religion = country.Religion,
			PrimaryColor = country.Color1 is { } c1 ? new CoaColor(c1.R, c1.G, c1.B, false) : new CoaColor(0, 0, 0, true),
			Color2 = country.Color2 is { } c2 ? new CoaColor(c2.R, c2.G, c2.B, false) : null,
			Color3 = country.Color3 is { } c3 ? new CoaColor(c3.R, c3.G, c3.B, false) : null,
		};

		var coa = dynamicGenerator.Generate(country.CoaData, country.Flag, context, out var error);
		if (coa is null) {
			Logger.Warn($"Could not generate dynamic CoA for {country.Tag} from save seed: {error}");
			return;
		}
		generatedCoas[country.Flag] = coa;
	}
	private void RegisterKeys(Parser parser) {
		parser.RegisterRegex(CommonRegexes.Variable, (reader, variableName) => { // for variables like "@smCross = 0.22"
			var variableValue = reader.GetString();
			variablesToOutput[variableName[1..]] = variableValue;
		});
		parser.RegisterKeyword("template", ParserHelpers.IgnoreItem); // we don't need templates, we need CoAs!
		parser.RegisterRegex(CommonRegexes.Catchall, (reader, flagName) => coasMap[flagName] = reader.GetStringOfItem().ToString());
	}

	public void ParseCoAs(IEnumerable<string> coaDefinitionStrings) {
		var parser = new Parser(implicitVariableHandling: true);
		RegisterKeys(parser);
		foreach (var coaDefinitionString in coaDefinitionStrings) {
			parser.ParseStream(new BufferedReader(coaDefinitionString));
		}
	}

	public string? GetCoaForFlagName(string flagName, bool warnIfMissing) {
		if (coasMap.TryGetValue(flagName, out string? value)) {
			return value;
		}
		if (generatedCoas.TryGetValue(flagName, out value)) {
			return value;
		}
		if (warnIfMissing) {
			Logger.Warn($"No CoA defined for flag name {flagName}.");
		}
		return null;
	}
	
	/// <summary>
	/// For a given collection of flag names, returns ones that don't have a defined CoA.
	/// </summary>
	public FrozenSet<string> GetAllMissingFlagKeys(string[] flagKeys) {
		var existingFlagKeys = coasMap.Keys.Concat(generatedCoas.Keys).ToFrozenSet();
		return flagKeys.Where(flagKey => !existingFlagKeys.Contains(flagKey)).ToFrozenSet();
	}

	private readonly Dictionary<string, string> coasMap = [];
	private readonly Dictionary<string, string> generatedCoas = [];
	
	private readonly Dictionary<string, object> variablesToOutput = new();
	public IReadOnlyDictionary<string, object> VariablesToOutput => variablesToOutput;
}