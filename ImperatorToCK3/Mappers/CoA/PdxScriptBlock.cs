using System.Collections.Generic;

namespace ImperatorToCK3.Mappers.CoA;

/// <summary>
/// Minimal parser for the PDX script syntax used by Imperator's coat of arms data.
/// It keeps duplicate keys and declaration order, which the engine's weighted lists rely on.
/// </summary>
internal sealed class PdxScriptBlock {
	public List<(string Key, object? Value)> Entries { get; } = [];

	public object? Find(string key) {
		foreach (var (entryKey, value) in Entries) {
			if (entryKey == key) {
				return value;
			}
		}
		return null;
	}

	public IEnumerable<object?> FindAll(string key) {
		foreach (var (entryKey, value) in Entries) {
			if (entryKey == key) {
				yield return value;
			}
		}
	}
}
