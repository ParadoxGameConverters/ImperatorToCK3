using commonItems;

namespace ImperatorToCK3.Imperator.Countries;

internal sealed record CountryCoaData(string RootType, ulong? Identity, uint Seed) {
	public static CountryCoaData Parse(BufferedReader reader) {
		var rootType = "";
		ulong? identity = null;
		uint seed = 0;

		var rootParser = new Parser(implicitVariableHandling: false);
		rootParser.RegisterKeyword("type", rootReader => rootType = rootReader.GetString());
		rootParser.RegisterKeyword("identity", rootReader => identity = rootReader.GetULong());
		rootParser.IgnoreAndLogUnregisteredItems();

		var parser = new Parser(implicitVariableHandling: false);
		parser.RegisterKeyword("root", rootReader => rootParser.ParseStream(rootReader));
		parser.RegisterKeyword("seed", seedReader => {
			// The save stores the seed as a signed 32-bit integer. E.g. -1061840653 is 0xC0.. as uint.
			seed = unchecked((uint)seedReader.GetInt());
		});
		parser.IgnoreAndLogUnregisteredItems();
		parser.ParseStream(reader);

		return new CountryCoaData(rootType, identity, seed);
	}
}
