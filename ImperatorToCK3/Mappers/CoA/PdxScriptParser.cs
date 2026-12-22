using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ImperatorToCK3.Mappers.CoA;

internal static class PdxScriptParser {
	public static PdxScriptBlock Parse(string text) {
		var tokens = Tokenize(text);
		var index = 0;
		return ParseBlock(tokens, ref index);
	}

	private static List<string> Tokenize(string text) {
		var tokens = new List<string>();
		var i = 0;
		while (i < text.Length) {
			var c = text[i];
			if (c == '#') {
				i = SkipComment(text, i);
				continue;
			}
			if (char.IsWhiteSpace(c)) {
				++i;
				continue;
			}
			if (c == '"') {
				i = ReadQuotedToken(text, i, tokens);
				continue;
			}
			if (c is '{' or '}') {
				tokens.Add(c.ToString());
				++i;
				continue;
			}
			if (TryReadOperator(text, ref i, tokens)) {
				continue;
			}
			i = ReadWordToken(text, i, tokens);
		}
		return tokens;
	}

	private static PdxScriptBlock ParseBlock(List<string> tokens, ref int index) {
		var block = new PdxScriptBlock();
		while (index < tokens.Count) {
			var token = tokens[index];
			if (token == "}") {
				++index;
				return block;
			}
			if (token is "=" or "{" or "}") {
				++index;
				continue;
			}
			if (index + 1 < tokens.Count && tokens[index + 1] == "=") {
				var key = Unquote(token);
				index += 2;
				if (index >= tokens.Count) {
					break;
				}
				var value = ParseValue(tokens, ref index);
				block.Entries.Add((key, value));
				continue;
			}
			// Comparisons in triggers are written as `left <= right` without `=`.
			if (index + 2 < tokens.Count && IsComparisonOperator(tokens[index + 1])) {
				var left = Unquote(token);
				var comparisonOperator = tokens[index + 1];
				var right = Unquote(tokens[index + 2]);
				block.Entries.Add(("__comparison__", new PdxScriptComparison(left, comparisonOperator, right)));
				index += 3;
				continue;
			}
			if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) {
				block.Entries.Add(("__bare__", token));
			}
			++index;
		}
		return block;
	}

	private static object? ParseValue(List<string> tokens, ref int index) {
		if (index >= tokens.Count) {
			return null;
		}
		var token = tokens[index];
		if (token == "{") {
			++index;
			return ParseBlock(tokens, ref index);
		}
		if (token == "list" && index + 1 < tokens.Count) {
			index += 2;
			return new PdxScriptListReference(Unquote(tokens[index - 1]));
		}
		if (token is "hsv" or "rgb" && index + 1 < tokens.Count && tokens[index + 1] == "{") {
			return ParseColor(token, tokens, ref index);
		}
		return ParseScalar(tokens, ref index);
	}

	private static object ParseColor(string kind, List<string> tokens, ref int index) {
		index += 2;
		var values = new List<float>();
		while (index < tokens.Count && tokens[index] != "}" && values.Count < 3) {
			if (float.TryParse(tokens[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) {
				values.Add(number);
			}
			++index;
		}
		index = SkipToClosingBrace(tokens, index);
		FillMissingColorValues(values);
		return kind == "hsv"
			? new PdxScriptHsvValue(values[0], values[1], values[2])
			: new PdxScriptRgbValue(values[0], values[1], values[2]);
	}

	private static int SkipToClosingBrace(List<string> tokens, int index) {
		while (index < tokens.Count && tokens[index] != "}") {
			++index;
		}
		return index < tokens.Count ? index + 1 : index;
	}

	private static void FillMissingColorValues(List<float> values) {
		while (values.Count < 3) {
			values.Add(0);
		}
	}

	private static object ParseScalar(List<string> tokens, ref int index) {
		var token = tokens[index++];
		if (token.StartsWith('"') && token.EndsWith('"') && token.Length >= 2) {
			return token[1..^1];
		}
		if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) {
			return token;
		}
		return new PdxScriptIdentifier(token);
	}

	private static string Unquote(string token) {
		if (token.Length >= 2 && token[0] == '"' && token[^1] == '"') {
			return token[1..^1];
		}
		return token;
	}

	private static bool IsComparisonOperator(string token) => token is "<" or ">" or "<=" or ">=" or "==" or "!=";

	private static int SkipComment(string text, int i) {
		while (i < text.Length && text[i] != '\n' && text[i] != '\r') {
			++i;
		}
		return i;
	}

	private static int ReadQuotedToken(string text, int i, List<string> tokens) {
		var sb = new StringBuilder();
		++i;
		while (i < text.Length && text[i] != '"') {
			if (text[i] == '\\' && i + 1 < text.Length) {
				++i;
			}
			sb.Append(text[i]);
			++i;
		}
		++i; // closing quote
		tokens.Add("\"" + sb + "\"");
		return i;
	}

	private static bool TryReadOperator(string text, ref int i, List<string> tokens) {
		var c = text[i];
		if (c is not ('<' or '>' or '!' or '=')) {
			return false;
		}
		if (i + 1 < text.Length && text[i + 1] == '=') {
			tokens.Add(text.Substring(i, 2));
			i += 2;
			return true;
		}
		if (c is '<' or '>' or '=') {
			tokens.Add(c.ToString());
			++i;
			return true;
		}
		return false;
	}

	private static int ReadWordToken(string text, int i, List<string> tokens) {
		var start = i;
		while (i < text.Length) {
			var ch = text[i];
			if (char.IsWhiteSpace(ch) || ch is '#' or '{' or '}' or '=' or '>' or '<' or '!' || ch == '"') {
				break;
			}
			++i;
		}
		if (i == start) {
			return i + 1;
		}
		tokens.Add(text.Substring(start, i - start));
		return i;
	}
}
