using commonItems;
using commonItems.Collections;
using commonItems.Mods;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace ImperatorToCK3.CK3.Titles;

internal sealed class TitleTypeCollection : ConcurrentIdObjectCollection<string, TitleTypeDefinition> {
	public const string DefaultStaticId = "title_type_default_static";
	public const string DefaultDynamicId = "title_type_default_dynamic";
	public const string MercenaryCompanyId = "title_type_mercenary_company";
	public const string HolyOrderId = "title_type_holy_order";
	public const string LandlessAdventurerId = "title_type_landless_adventurer";
	public const string NomadId = "title_type_nomad";
	public const string NobleFamilyId = "title_type_noble_family";
	public const string CardinalId = "title_type_cardinal";
	public const string EcclesiasticalId = "title_type_ecclesiastical";
	public const string MerchantFamilyId = "title_type_merchant_family";
	public const string RepublicId = "title_type_republic";

	private ImmutableArray<(string Prefix, TitleTypeDefinition Type)> prefixIndex = [];
	private readonly System.Threading.Lock prefixIndexLock = new();

	public TitleTypeCollection() {
		// Built-in fallback matching CK3's common/title_types/00_title_types.txt.
		// Definitions loaded from the game/mod filesystem replace these entries.
		base.Add(new TitleTypeDefinition(DefaultStaticId, prefix: null));
		base.Add(new TitleTypeDefinition(DefaultDynamicId, prefix: null));
		base.Add(new TitleTypeDefinition(MercenaryCompanyId, "mc", landless: true));
		base.Add(new TitleTypeDefinition(HolyOrderId, "ho", landless: true));
		base.Add(new TitleTypeDefinition(LandlessAdventurerId, "laamp", landless: true));
		base.Add(new TitleTypeDefinition(NomadId, "nomad"));
		base.Add(new TitleTypeDefinition(NobleFamilyId, "nf", landless: true, nobleFamily: true));
		base.Add(new TitleTypeDefinition(CardinalId, "cd", landless: true));
		base.Add(new TitleTypeDefinition(EcclesiasticalId, "et", landless: true));
		base.Add(new TitleTypeDefinition(MerchantFamilyId, "merchant", landless: true, nobleFamily: true));
		base.Add(new TitleTypeDefinition(RepublicId, "republic"));
		RebuildPrefixIndex();
	}

	public void LoadFrom(ModFilesystem modFilesystem) {
		var parser = new Parser(implicitVariableHandling: true);
		parser.RegisterRegex(CommonRegexes.String, (reader, typeId) => {
			AddOrReplace(new TitleTypeDefinition(typeId, reader));
		});
		parser.RegisterRegex(CommonRegexes.Catchall, (reader, _) => ParserHelpers.IgnoreItem(reader));
		parser.ParseGameFolder("common/title_types", modFilesystem, "txt", recursive: true);
	}

	public TitleTypeDefinition? GetDefinition(string typeId) {
		return TryGetValue(typeId, out var definition) ? definition : null;
	}

	public override void Add(TitleTypeDefinition obj) {
		base.Add(obj);
		RebuildPrefixIndex();
	}

	public override void AddOrReplace(TitleTypeDefinition obj) {
		base.AddOrReplace(obj);
		RebuildPrefixIndex();
	}

	public override bool TryAdd(TitleTypeDefinition obj) {
		var added = base.TryAdd(obj);
		if (added) {
			RebuildPrefixIndex();
		}
		return added;
	}

	public override void Remove(string key) {
		base.Remove(key);
		RebuildPrefixIndex();
	}

	public new void Clear() {
		base.Clear();
		RebuildPrefixIndex();
	}

	public new int RemoveAll(Func<TitleTypeDefinition, bool> predicate) {
		var removedCount = base.RemoveAll(predicate);
		if (removedCount > 0) {
			RebuildPrefixIndex();
		}
		return removedCount;
	}

	public string GetTypeForId(string titleId) {
		if (string.IsNullOrEmpty(titleId)) {
			return DefaultStaticId;
		}

		bool isDynamic = titleId.StartsWith("x_", StringComparison.Ordinal);
		var candidate = isDynamic ? titleId[2..] : titleId;
		if (candidate.Length >= 3 && candidate[1] == '_' && IsTierPrefix(candidate[0])) {
			var remainder = candidate[2..];
			foreach (var (prefix, type) in prefixIndex) {
				if (remainder.StartsWith(prefix, StringComparison.Ordinal) &&
					remainder.Length > prefix.Length + 1 &&
					remainder[prefix.Length] == '_') {
					return type.Id;
				}
			}
		}

		return isDynamic ? DefaultDynamicId : DefaultStaticId;
	}

	private void RebuildPrefixIndex() {
		var prefixes = new List<(string Prefix, TitleTypeDefinition Type)>();
		foreach (var type in this) {
			if (!string.IsNullOrEmpty(type.Prefix)) {
				prefixes.Add((type.Prefix, type));
			}
		}
		// Prefer longer prefixes so a prefix that contains underscores wins over a shorter one.
		lock (prefixIndexLock) {
			prefixIndex = [..prefixes
				.OrderByDescending(p => p.Prefix.Length)
				.ThenBy(p => p.Prefix, StringComparer.Ordinal)
				.ThenBy(p => p.Type.Id, StringComparer.Ordinal)];
		}
	}

	private static bool IsTierPrefix(char c) {
		return c is 'b' or 'c' or 'd' or 'k' or 'e' or 'h';
	}
}
