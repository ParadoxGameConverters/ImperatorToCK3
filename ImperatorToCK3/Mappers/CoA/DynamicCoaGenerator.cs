using commonItems;
using commonItems.Mods;
using ImperatorToCK3.Imperator.Countries;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ImperatorToCK3.Mappers.CoA;

internal sealed class DynamicCoaGenerator {
	private readonly Dictionary<string, PdxScriptBlock> templateLists;
	private readonly Dictionary<string, PdxScriptBlock> templates;
	private readonly Dictionary<string, PdxScriptBlock> colorLists;
	private readonly Dictionary<string, PdxScriptBlock> textureLists;
	private readonly Dictionary<string, PdxScriptBlock> scriptedTriggers;
	private readonly Dictionary<string, CoaColor> namedColors;

	public DynamicCoaGenerator(
		ModFilesystem imperatorModFS,
		IReadOnlyDictionary<string, CoaColor>? namedColorsOverride = null
	) {
		templateLists = [];
		templates = [];
		colorLists = [];
		textureLists = [];
		scriptedTriggers = [];
		namedColors = new(StringComparer.OrdinalIgnoreCase);

		LoadTemplateLists(imperatorModFS);
		LoadTemplates(imperatorModFS);
		LoadScriptedTriggers(imperatorModFS);
		if (namedColorsOverride is not null) {
			foreach (var (name, color) in namedColorsOverride) {
				namedColors[name] = color;
			}
		} else {
			LoadNamedColors(imperatorModFS);
		}
	}

	public bool HasTemplates => templateLists.ContainsKey("all") && templates.Count > 0;

	/// <summary>
	/// Generates a CoA definition string for the given country's saved dynamic CoA data.
	/// Returns null when the CoA is unsupported or malformed.
	/// </summary>
	public string? Generate(CountryCoaData coaData, string flag, CoaGenerationContext context, out string? error) {
		error = null;
		if (!string.Equals(coaData.RootType, "ctry", StringComparison.OrdinalIgnoreCase)) {
			error = $"Unsupported dynamic CoA root type '{coaData.RootType}'.";
			return null;
		}
		if (!templateLists.TryGetValue("all", out var allList)) {
			error = "Dynamic CoA template list 'all' is missing.";
			return null;
		}

		var templateSeed = unchecked(coaData.Seed + MurmurHash3_32(Encoding.ASCII.GetBytes(flag)));
		var templateName = SelectString(allList, templateSeed, context);
		if (templateName is null) {
			error = "Dynamic CoA template list selected no template.";
			return null;
		}
		if (!templates.TryGetValue(templateName, out var template)) {
			error = $"Dynamic CoA template '{templateName}' is not defined.";
			return null;
		}

		return GenerateFromTemplate(templateName, template, templateSeed, context, ref error);
	}

	private string? GenerateFromTemplate(
		string templateName,
		PdxScriptBlock template,
		uint templateSeed,
		CoaGenerationContext context,
		ref string? error
	) {
		// Template instantiation offsets, in the order the engine draws them.
		var pattern = ResolveStringField(template.Find("pattern"), unchecked(templateSeed + 0x7922), context)
			?? "pattern_solid.tga";
		var color1 = ResolveColorField(template.Find("color1"), unchecked(templateSeed + 0x5d0d), context);
		var color2 = ResolveColorField(template.Find("color2"), unchecked(templateSeed + 0xee3c), context);
		var color3 = ResolveColorField(template.Find("color3"), unchecked(templateSeed + 0x6d9c), context);
		var color4 = ResolveColorField(template.Find("color4"), unchecked(templateSeed + 0x156e3), context);
		var color5 = ResolveColorField(template.Find("color5"), unchecked(templateSeed + 0x1637b), context);
		var templateColors = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) {
			["color1"] = color1,
			["color2"] = color2,
			["color3"] = color3,
			["color4"] = color4,
			["color5"] = color5,
		};

		var parts = new List<string> { $"pattern=\"{pattern}\"" };
		AppendColor(parts, "color1", color1);
		AppendColor(parts, "color2", color2);
		AppendColor(parts, "color3", color3);
		AppendColor(parts, "color4", color4);
		AppendColor(parts, "color5", color5);

		var layerSeed = unchecked(templateSeed + 0x618c);
		foreach (var emblemBlock in template.FindAll("colored_emblem")) {
			if (emblemBlock is not PdxScriptBlock emblem) {
				continue;
			}
			var emblemDefinition = BuildColoredEmblem(templateName, emblem, layerSeed, context, templateColors, ref error);
			if (emblemDefinition is null) {
				return null;
			}
			parts.Add(emblemDefinition);
			layerSeed = unchecked(layerSeed + 0x4edd);
		}
		return $"{{ {string.Join(' ', parts)} }}";
	}

	private static void AppendColor(List<string> parts, string key, string? value) {
		if (value is not null) {
			parts.Add($"{key}={value}");
		}
	}

	private string? BuildColoredEmblem(
		string templateName,
		PdxScriptBlock emblem,
		uint layerSeed,
		CoaGenerationContext context,
		IReadOnlyDictionary<string, string?> templateColors,
		ref string? error
	) {
		var texture = ResolveStringField(emblem.Find("texture"), unchecked(layerSeed + 0x11c5b), context);
		if (texture is null) {
			error = $"Dynamic CoA template '{templateName}' selected no colored emblem texture.";
			return null;
		}
		var emblemParts = new List<string>();
		AppendColor(emblemParts, "color1", ResolveColorField(emblem.Find("color1"), unchecked(layerSeed + 0x4edd), context, templateColors));
		AppendColor(emblemParts, "color2", ResolveColorField(emblem.Find("color2"), unchecked(layerSeed + 0x7249), context, templateColors));
		AppendColor(emblemParts, "color3", ResolveColorField(emblem.Find("color3"), unchecked(layerSeed + 0xbd0a), context, templateColors));
		emblemParts.Add($"texture=\"{texture}\"");
		var mask = ParseMask(emblem.Find("mask"));
		if (mask is not null) {
			emblemParts.Add($"mask={{ {mask} }}");
		}
		AppendInstances(emblemParts, emblem);
		return $"colored_emblem={{ {string.Join(' ', emblemParts)} }}";
	}

	private static void AppendInstances(List<string> emblemParts, PdxScriptBlock emblem) {
		var instances = emblem.FindAll("instance").OfType<PdxScriptBlock>().ToList();
		if (instances.Count == 0) {
			instances.Add(new PdxScriptBlock()); // default instance
		}
		foreach (var instance in instances) {
			var geometry = ParseInstance(instance);
			if (geometry.IsDefault && instances.Count == 1) {
				// Engine's serializer omits a single default instance.
				continue;
			}
			var fields = new List<string>();
			if (!geometry.IsDefaultPosition) {
				fields.Add($"position={{ {Fmt(geometry.PosX)} {Fmt(geometry.PosY)} }}");
			}
			if (!geometry.IsDefaultScale) {
				fields.Add($"scale={{ {Fmt(geometry.ScaleX)} {Fmt(geometry.ScaleY)} }}");
			}
			if (geometry.Depth != 0.01f) {
				fields.Add($"depth={Fmt(geometry.Depth)}");
			}
			if (geometry.Rotation != 0) {
				fields.Add($"rotation={geometry.Rotation}");
			}
			emblemParts.Add(fields.Count == 0 ? "instance={ }" : $"instance={{ {string.Join(' ', fields)} }}");
		}
	}

	private static string? ParseMask(object? maskValue) {
		if (maskValue is not PdxScriptBlock maskBlock) {
			return null;
		}
		var flags = new HashSet<int>();
		foreach (var (key, value) in maskBlock.Entries) {
			if (key == "__bare__" && value is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) {
				flags.Add(parsed);
			}
		}
		if (flags.Contains(1) && flags.Contains(2) && flags.Contains(3)) {
			// All three mask channels enabled is the default state and is not serialized.
			return null;
		}
		return $"{MaskValue(flags, 1)} {MaskValue(flags, 2)} {MaskValue(flags, 3)}";
	}

	private static string MaskValue(HashSet<int> flags, int index) => flags.Contains(index) ? index.ToString(CultureInfo.InvariantCulture) : "0";

	private sealed record InstanceGeometry(float ScaleX, float ScaleY, float PosX, float PosY, int Rotation, float Depth) {
		public bool IsDefaultScale => ScaleX == 1f && ScaleY == 1f;
		public bool IsDefaultPosition => PosX == 0.5f && PosY == 0.5f;
		public bool IsDefault => IsDefaultScale && IsDefaultPosition && Rotation == 0 && Depth == 0.01f;
	}

	private static InstanceGeometry ParseInstance(PdxScriptBlock instance) {
		var scale = ReadPair(instance.Find("scale"), 1f, 1f);
		var position = ReadPair(instance.Find("position"), 0.5f, 0.5f);
		var rotation = 0;
		if (instance.Find("rotation") is string rotationStr && int.TryParse(rotationStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRotation)) {
			rotation = parsedRotation;
		}
		var depth = 0.01f;
		if (instance.Find("depth") is string depthStr && float.TryParse(depthStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDepth)) {
			depth = parsedDepth;
		}
		return new InstanceGeometry(scale.X, scale.Y, position.X, position.Y, rotation, depth);
	}

	private static (float X, float Y) ReadPair(object? value, float defaultX, float defaultY) {
		if (value is not PdxScriptBlock block) {
			return (defaultX, defaultY);
		}
		float x = defaultX, y = defaultY;
		var index = 0;
		foreach (var (key, entryValue) in block.Entries) {
			if (key == "__bare__" && entryValue is string s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) {
				if (index == 0) {
					x = parsed;
				} else if (index == 1) {
					y = parsed;
				}
				++index;
			}
		}
		return (x, y);
	}

	private static string Fmt(float value) => value.ToString("0.000000", CultureInfo.InvariantCulture);

	private string? ResolveStringField(object? field, uint seed, CoaGenerationContext context) {
		if (field is string literal) {
			return literal;
		}
		if (field is PdxScriptIdentifier literalId) {
			return literalId.Value;
		}
		if (field is PdxScriptListReference listRef) {
			if (!textureLists.TryGetValue(listRef.Name, out var list) && !templateLists.TryGetValue(listRef.Name, out list)) {
				return null;
			}
			return SelectString(list, seed, context);
		}
		if (field is PdxScriptBlock block) {
			return SelectString(block, seed, context);
		}
		return null;
	}

	private string? ResolveColorField(object? field, uint seed, CoaGenerationContext context, IReadOnlyDictionary<string, string?>? templateColors = null) {
		if (TryResolveColorReference(field, templateColors, out var referenced)) {
			return referenced;
		}
		if (field is PdxScriptListReference listRef) {
			return colorLists.TryGetValue(listRef.Name, out var list) ? SelectString(list, seed, context) : null;
		}
		if (field is PdxScriptBlock block) {
			return SelectString(block, seed, context);
		}
		return null;
	}

	private static bool TryResolveColorReference(object? field, IReadOnlyDictionary<string, string?>? templateColors, out string? value) {
		value = field switch {
			string literal => literal,
			PdxScriptIdentifier literalId => literalId.Value,
			_ => null,
		};
		if (value is null) {
			return false;
		}
		if (templateColors is not null && templateColors.TryGetValue(value, out var referenced) && referenced is not null) {
			value = referenced;
		}
		return true;
	}

	private string? SelectString(PdxScriptBlock weightedList, uint seed, CoaGenerationContext context) {
		var entries = new List<(int Weight, string Value)>();
		var children = new List<(PdxScriptBlock Block, int Weight)>();
		CollectWeightedEntries(weightedList, entries, children);
		var weights = BuildSelectionWeights(entries, children, context);
		var index = PickWeightedIndex(weights, seed);
		if (index < 0) {
			return null;
		}
		if (index < entries.Count) {
			return entries[index].Value;
		}
		var childIndex = index - entries.Count;
		if (childIndex < 0 || childIndex >= children.Count) {
			return null;
		}
		var childBlock = children[childIndex].Block;
		// Nested selection uses the same seed, without the trigger entry.
		return SelectString(RemoveTriggerEntries(childBlock), seed, context);
	}

	private static void CollectWeightedEntries(
		PdxScriptBlock weightedList,
		List<(int Weight, string Value)> entries,
		List<(PdxScriptBlock Block, int Weight)> children
	) {
		foreach (var (key, value) in weightedList.Entries) {
			if (key == "special_selection") {
				if (value is PdxScriptBlock child) {
					children.Add((child, SumPositiveWeights(child)));
				}
				continue;
			}
			if (key is "trigger" or "__comparison__" or "__bare__") {
				continue;
			}
			if (!TryParseWeight(key, out var weight) || value is PdxScriptBlock) {
				continue;
			}
			var stringValue = ValueAsString(value);
			if (stringValue is not null) {
				entries.Add((weight, stringValue));
			}
		}
	}

	private List<int> BuildSelectionWeights(
		List<(int Weight, string Value)> entries,
		List<(PdxScriptBlock Block, int Weight)> children,
		CoaGenerationContext context
	) {
		var weights = entries.Select(e => e.Weight).ToList();
		foreach (var (child, childWeight) in children) {
			weights.Add(IsChildActive(child, context) ? childWeight : 0);
		}
		return weights;
	}

	private bool IsChildActive(PdxScriptBlock child, CoaGenerationContext context) {
		var trigger = child.Find("trigger") as PdxScriptBlock;
		return trigger is null || EvaluateTriggerBlock(trigger, context);
	}

	private static PdxScriptBlock RemoveTriggerEntries(PdxScriptBlock childBlock) {
		var inner = new PdxScriptBlock();
		foreach (var entry in childBlock.Entries) {
			if (entry.Key != "trigger") {
				inner.Entries.Add(entry);
			}
		}
		return inner;
	}

	private static int SumPositiveWeights(PdxScriptBlock block) {
		var sum = 0;
		foreach (var (key, value) in block.Entries) {
			if (key == "special_selection") {
				if (value is PdxScriptBlock childBlock) {
					var childWeight = SumPositiveWeights(childBlock);
					if (childWeight > 0) {
						sum = unchecked(sum + childWeight);
					}
				}
				continue;
			}
			if (!TryParseWeight(key, out var weight) || weight <= 0) {
				continue;
			}
			if (value is PdxScriptBlock) {
				continue;
			}
			sum = unchecked(sum + weight);
		}
		return sum;
	}

	private static bool TryParseWeight(string key, out int weight) {
		return int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out weight);
	}

	/// <summary>
	/// Engine weighted picker: sums positive weights, hashes the seed, takes the remainder,
	/// then returns the first entry whose cumulative weight exceeds the remainder.
	/// </summary>
	internal static int PickWeightedIndex(IReadOnlyList<int> weights, uint seed) {
		ulong total = 0;
		foreach (var weight in weights) {
			if (weight > 0) {
				total += (uint)weight;
			}
		}
		if (total == 0) {
			return -1;
		}
		var hashed = EngineHash(seed);
		ulong pick = (uint)hashed % total;
		ulong accumulated = 0;
		for (var i = 0; i < weights.Count; ++i) {
			if (weights[i] <= 0) {
				continue;
			}
			accumulated += (uint)weights[i];
			if (pick < accumulated) {
				return i;
			}
		}
		return -1;
	}

	internal static uint EngineHash(uint seed) {
		unchecked {
			uint x = ((seed >> 8) ^ seed) + 0x68e31da4u;
			x = ((x << 8) ^ x) * 0x1b56c4e9u;
			x = ((x >> 8) ^ x) * 0x92d68ca2u;
			return ((x >> 8) ^ x) & 0x7fffffff;
		}
	}

	/// <summary>
	/// MurmurHash3 32-bit (x86 variant) matching Imperator's tag hash.
	/// </summary>
	internal static uint MurmurHash3_32(byte[] data, uint seed = 0) {
		unchecked {
			const uint c1 = 0xcc9e2d51u;
			const uint c2 = 0x1b873593u;
			uint h1 = seed;
			var blockCount = data.Length / 4;
			for (var i = 0; i < blockCount; ++i) {
				var k1 = (uint)(data[i * 4] | (data[(i * 4) + 1] << 8) | (data[(i * 4) + 2] << 16) | (data[(i * 4) + 3] << 24));
				k1 *= c1;
				k1 = (k1 << 15) | (k1 >> 17);
				k1 *= c2;
				h1 ^= k1;
				h1 = (h1 << 13) | (h1 >> 19);
				h1 = (h1 * 5) + 0xe6546b64u;
			}
			uint tail = 0;
			var tailIndex = blockCount * 4;
			switch (data.Length & 3) {
				case 3:
					tail ^= (uint)data[tailIndex + 2] << 16;
					goto case 2;
				case 2:
					tail ^= (uint)data[tailIndex + 1] << 8;
					goto case 1;
				case 1:
					tail ^= data[tailIndex];
					tail *= c1;
					tail = (tail << 15) | (tail >> 17);
					tail *= c2;
					h1 ^= tail;
					break;
			}
			h1 ^= (uint)data.Length;
			h1 ^= h1 >> 16;
			h1 *= 0x85ebca6bu;
			h1 ^= h1 >> 13;
			h1 *= 0xc2b2ae35u;
			h1 ^= h1 >> 16;
			return h1;
		}
	}

	internal static uint GetDefaultCountryCoaSeed(string tag) {
		var hash = MurmurHash3_32(Encoding.ASCII.GetBytes(tag), 0);
		return unchecked(hash * 0xd1779fu);
	}

	private bool EvaluateTriggerBlock(PdxScriptBlock block, CoaGenerationContext context) {
		foreach (var (key, value) in block.Entries) {
			if (key == "__bare__") {
				continue;
			}
			if (key == "__comparison__" && value is PdxScriptComparison comparison) {
				if (!EvaluateComparison(comparison, context)) {
					return false;
				}
				continue;
			}
			var upperKey = key.ToUpperInvariant();
			if (IsLogicalOperator(upperKey)) {
				if (!EvaluateLogicalOperator(upperKey, value, context)) {
					return false;
				}
				continue;
			}
			if (!EvaluateSimpleTrigger(key, value, context)) {
				return false;
			}
		}
		return true;
	}

	private static bool IsLogicalOperator(string upperKey) =>
		upperKey is "OR" or "NOR" or "AND" or "NAND" or "NOT";

	private bool EvaluateLogicalOperator(string upperKey, object? value, CoaGenerationContext context) {
		if (value is not PdxScriptBlock block) {
			return upperKey == "NOT";
		}
		return upperKey switch {
			"OR" => BlockEntriesEvaluateTrue(block, context),
			"NOR" => !BlockEntriesEvaluateTrue(block, context),
			"AND" => EvaluateTriggerBlock(block, context),
			"NAND" => !EvaluateTriggerBlock(block, context),
			"NOT" => !EvaluateTriggerBlock(block, context),
			_ => false,
		};
	}

	private bool EvaluateSimpleTrigger(string key, object? value, CoaGenerationContext context) {
		return key.ToUpperInvariant() switch {
			"COUNTRY_CULTURE_GROUP" => StringEquals(context.CultureGroup, ValueAsString(value)),
			"PRIMARY_CULTURE" => StringEquals(context.PrimaryCulture, ValueAsString(value)),
			"RELIGION" => StringEquals(context.Religion, ValueAsString(value)),
			"ROOT.COLOR" => EvaluateRootColorTrigger(value, context.PrimaryColor, context),
			"ROOT.COLOR1" => EvaluateRootColorTrigger(value, context.Color1 ?? context.PrimaryColor, context),
			"ROOT.COLOR2" => EvaluateRootColorTrigger(value, context.Color2 ?? context.PrimaryColor, context),
			"ROOT.COLOR3" => EvaluateRootColorTrigger(value, context.Color3 ?? context.PrimaryColor, context),
			_ => !scriptedTriggers.TryGetValue(key, out var scriptedTrigger) ||
				EvaluateScriptedTrigger(value, scriptedTrigger, context),
		};
	}

	private bool EvaluateRootColorTrigger(object? value, CoaColor color, CoaGenerationContext context) {
		return value is not PdxScriptBlock colorBlock || EvaluateColorBlock(colorBlock, color);
	}

	private bool BlockEntriesEvaluateTrue(PdxScriptBlock block, CoaGenerationContext context) {
		foreach (var (key, value) in block.Entries) {
			if (key == "__bare__") {
				continue;
			}
			var single = new PdxScriptBlock();
			single.Entries.Add((key, value));
			if (EvaluateTriggerBlock(single, context)) {
				return true;
			}
		}
		return false;
	}

	private bool EvaluateScriptedTrigger(object? value, PdxScriptBlock triggerBlock, CoaGenerationContext context) {
		if (value is PdxScriptBlock inlineBlock) {
			return EvaluateTriggerBlock(inlineBlock, context);
		}
		var stringValue = ValueAsString(value);
		if (string.Equals(stringValue, "yes", StringComparison.OrdinalIgnoreCase)) {
			return EvaluateTriggerBlock(triggerBlock, context);
		}
		if (string.Equals(stringValue, "no", StringComparison.OrdinalIgnoreCase)) {
			return !EvaluateTriggerBlock(triggerBlock, context);
		}
		return false;
	}

	private bool EvaluateComparison(PdxScriptComparison comparison, CoaGenerationContext context) {
		var leftValue = EvaluateComparisonOperand(comparison.Left, context);
		if (leftValue is null) {
			return false;
		}
		if (!float.TryParse(comparison.Right, NumberStyles.Float, CultureInfo.InvariantCulture, out var right)) {
			return false;
		}
		return comparison.Operator switch {
			"<" => leftValue.Value < right,
			">" => leftValue.Value > right,
			"<=" => leftValue.Value <= right,
			">=" => leftValue.Value >= right,
			"==" => Math.Abs(leftValue.Value - right) < 0.0001f,
			"!=" => Math.Abs(leftValue.Value - right) >= 0.0001f,
			_ => false,
		};
	}

	private static float? EvaluateComparisonOperand(string path, CoaGenerationContext context) {
		var parts = path.Split('.');
		if (parts.Length != 3 || !string.Equals(parts[0], "ROOT", StringComparison.OrdinalIgnoreCase)) {
			return null;
		}
		CoaColor? color;
		if (string.Equals(parts[1], "color", StringComparison.OrdinalIgnoreCase)) {
			color = context.PrimaryColor;
		} else if (string.Equals(parts[1], "color1", StringComparison.OrdinalIgnoreCase)) {
			color = context.Color1 ?? context.PrimaryColor;
		} else if (string.Equals(parts[1], "color2", StringComparison.OrdinalIgnoreCase)) {
			color = context.Color2 ?? context.PrimaryColor;
		} else if (string.Equals(parts[1], "color3", StringComparison.OrdinalIgnoreCase)) {
			color = context.Color3 ?? context.PrimaryColor;
		} else {
			return null;
		}
		var hsv = color.Value.ToHsv();
		return parts[2].ToLowerInvariant() switch {
			"hue" => hsv.H,
			"saturation" => hsv.S,
			"brightness" => hsv.V,
			"red" => hsv.H,
			"green" => hsv.S,
			"blue" => hsv.V,
			_ => null,
		};
	}

	private bool EvaluateColorBlock(PdxScriptBlock block, CoaColor color) {
		foreach (var (key, value) in block.Entries) {
			switch (key.ToLowerInvariant()) {
				case "is_color":
					if (!NamedColorEquals(ValueAsString(value), color)) {
						return false;
					}
					break;
				case "in_color_list":
					var listName = ValueAsString(value);
					if (!IsColorInList(color, listName)) {
						return false;
					}
					break;
				default:
					return false;
			}
		}
		return true;
	}

	private bool NamedColorEquals(string? name, CoaColor color) {
		if (name is null || !namedColors.TryGetValue(name, out var target)) {
			return false;
		}
		var a = color.ToHsv();
		var b = target.ToHsv();
		return Math.Abs(a.H - b.H) < 0.01f && Math.Abs(a.S - b.S) < 0.02f && Math.Abs(a.V - b.V) < 0.02f;
	}

	private bool IsColorInList(CoaColor color, string? listName) {
		if (listName is null || !colorLists.TryGetValue(listName, out var list)) {
			return false;
		}
		foreach (var (key, value) in list.Entries) {
			if (!TryParseWeight(key, out _)) {
				continue;
			}
			var entryName = ValueAsString(value);
			if (entryName is not null && NamedColorEquals(entryName, color)) {
				return true;
			}
		}
		return false;
	}

	private static bool StringEquals(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	private static string? ValueAsString(object? value) => value switch {
		string s => s,
		PdxScriptIdentifier id => id.Value,
		_ => null,
	};

	private void LoadTemplateLists(ModFilesystem modFS) {
		foreach (var filePath in GetSortedFiles(modFS, "common/coat_of_arms/template_lists")) {
			PdxScriptBlock root;
			try {
				root = PdxScriptParser.Parse(File.ReadAllText(filePath));
			} catch (Exception ex) {
				Logger.Warn($"Failed to parse CoA template list file {filePath}: {ex.Message}");
				continue;
			}
			foreach (var (listName, listValue) in root.Entries) {
				if (listValue is not PdxScriptBlock listBlock) {
					continue;
				}
				switch (listName) {
					case "coat_of_arms_template_lists":
						foreach (var (name, block) in listBlock.Entries) {
							if (block is PdxScriptBlock b) {
								templateLists[name] = b;
							}
						}
						break;
					case "pattern_texture_lists":
					case "colored_emblem_texture_lists":
					case "textured_emblem_texture_lists":
						foreach (var (name, block) in listBlock.Entries) {
							if (block is PdxScriptBlock b) {
								textureLists[name] = b;
							}
						}
						break;
					case "color_lists":
						foreach (var (name, block) in listBlock.Entries) {
							if (block is PdxScriptBlock b) {
								colorLists[name] = b;
							}
						}
						break;
				}
			}
		}
	}

	private void LoadTemplates(ModFilesystem modFS) {
		foreach (var filePath in GetSortedFiles(modFS, "common/coat_of_arms/coat_of_arms")) {
			PdxScriptBlock root;
			try {
				root = PdxScriptParser.Parse(File.ReadAllText(filePath));
			} catch (Exception ex) {
				Logger.Warn($"Failed to parse CoA file {filePath}: {ex.Message}");
				continue;
			}
			CollectTemplatesFrom(root);
		}
	}

	private void CollectTemplatesFrom(PdxScriptBlock block) {
		foreach (var (key, value) in block.Entries) {
			if (key == "template" && value is PdxScriptBlock templateContainer) {
				foreach (var (templateName, templateValue) in templateContainer.Entries) {
					if (templateValue is PdxScriptBlock templateBlock) {
						templates[templateName] = templateBlock;
					}
				}
			} else if (value is PdxScriptBlock nested) {
				CollectTemplatesFrom(nested);
			}
		}
	}

	private void LoadScriptedTriggers(ModFilesystem modFS) {
		const string triggersFolder = "common/scripted_triggers";
		foreach (var filePath in GetSortedFiles(modFS, triggersFolder)) {
			PdxScriptBlock root;
			try {
				root = PdxScriptParser.Parse(File.ReadAllText(filePath));
			} catch (Exception ex) {
				Logger.Warn($"Failed to parse scripted triggers file {filePath}: {ex.Message}");
				continue;
			}
			foreach (var (triggerName, triggerValue) in root.Entries) {
				if (triggerValue is PdxScriptBlock triggerBlock) {
					scriptedTriggers[triggerName] = triggerBlock;
				}
			}
		}
	}

	private void LoadNamedColors(ModFilesystem modFS) {
		foreach (var filePath in GetSortedFiles(modFS, "common/named_colors")) {
			PdxScriptBlock root;
			try {
				root = PdxScriptParser.Parse(File.ReadAllText(filePath));
			} catch (Exception ex) {
				Logger.Warn($"Failed to parse named colors file {filePath}: {ex.Message}");
				continue;
			}
			CollectNamedColors(root);
		}
	}

	private void CollectNamedColors(PdxScriptBlock block) {
		foreach (var (key, value) in block.Entries) {
			if (key == "colors" && value is PdxScriptBlock colorsBlock) {
				foreach (var (colorName, colorValue) in colorsBlock.Entries) {
					switch (colorValue) {
						case PdxScriptHsvValue hsv:
							namedColors[colorName] = new CoaColor(hsv.H, hsv.S, hsv.V, true);
							break;
						case PdxScriptRgbValue rgb:
							namedColors[colorName] = new CoaColor(rgb.R, rgb.G, rgb.B, false);
							break;
					}
				}
			} else if (value is PdxScriptBlock nested) {
				CollectNamedColors(nested);
			}
		}
	}

	private static IEnumerable<string> GetSortedFiles(ModFilesystem modFS, string folder) {
		var files = modFS.GetAllFilesInFolderRecursive(folder);
		return files
			.Where(f => f.RelativePath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
			.OrderBy(f => f.RelativePath, StringComparer.Ordinal)
			.Select(f => f.AbsolutePath);
	}
}
