using commonItems;
using commonItems.Collections;

namespace ImperatorToCK3.CK3.Titles;

internal sealed class TitleTypeDefinition : IIdentifiable<string> {
	public string Id { get; }
	public string? Prefix { get; }
	public bool? Landless { get; }
	public bool? NobleFamily { get; }

	public TitleTypeDefinition(string id, BufferedReader reader) {
		Id = id;

		string? prefix = null;
		bool? topLevelLandless = null;
		bool? topLevelNobleFamily = null;
		bool? propertyLandless = null;
		bool? propertyNobleFamily = null;

		var parser = new Parser(implicitVariableHandling: true);
		parser.RegisterKeyword("prefix", r => prefix = r.GetString());
		parser.RegisterKeyword("landless", r => topLevelLandless = r.GetBool());
		parser.RegisterKeyword("noble_family", r => topLevelNobleFamily = r.GetBool());
		parser.RegisterKeyword("properties", r => {
			var propertiesParser = new Parser(implicitVariableHandling: true);
			propertiesParser.RegisterKeyword("landless", pr => propertyLandless = pr.GetBool());
			propertiesParser.RegisterKeyword("noble_family", pr => propertyNobleFamily = pr.GetBool());
			propertiesParser.RegisterRegex(CommonRegexes.Catchall, (pr, _) => ParserHelpers.IgnoreItem(pr));
			propertiesParser.ParseStream(r);
		});
		parser.RegisterRegex(CommonRegexes.Catchall, (r, _) => ParserHelpers.IgnoreItem(r));
		parser.ParseStream(reader);

		Prefix = prefix;
		Landless = propertyLandless ?? topLevelLandless;
		NobleFamily = propertyNobleFamily ?? topLevelNobleFamily;
	}

	public TitleTypeDefinition(string id, string? prefix, bool? landless = null, bool? nobleFamily = null) {
		Id = id;
		Prefix = prefix;
		Landless = landless;
		NobleFamily = nobleFamily;
	}
}
