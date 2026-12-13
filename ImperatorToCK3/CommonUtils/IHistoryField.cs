using commonItems;
using commonItems.Collections;
using System;
using System.Collections.Generic;

namespace ImperatorToCK3.CommonUtils;

internal interface IHistoryField : IIdentifiable<string> {
	internal List<KeyValuePair<string, object>> InitialEntries { get; }
	internal SortedDictionary<Date, List<KeyValuePair<string, object>>> DateToEntriesDict { get; }

	/// <summary>
	/// Whether any initial (undated) entries exist, without forcing the lazy backing collections to allocate.
	/// </summary>
	internal bool HasInitialEntries { get; }

	/// <summary>
	/// Whether any dated entries exist, without forcing the lazy backing collections to allocate.
	/// </summary>
	internal bool HasDatedEntries { get; }

	internal object? GetValue(Date? date);
	internal KeyValuePair<Date?, object?> GetLastEntryWithDate(Date? date) {
		if (date is not null && HasDatedEntries) {
			Date? lastDate = null;
			List<KeyValuePair<string, object>>? latestEntries = null;
			foreach (var datedEntries in DateToEntriesDict) {
				if (datedEntries.Key > date.Value) {
					break;
				}

				lastDate = datedEntries.Key;
				latestEntries = datedEntries.Value;
			}

			if (latestEntries is { Count: > 0 }) {
				return new(lastDate, latestEntries[^1].Value);
			}
		}

		return HasInitialEntries
			? new(key: null, InitialEntries[^1])
			: new KeyValuePair<Date?, object?>(key: null, value: null);
	}

	internal void RemoveHistoryPastDate(Date date) {
		if (!HasDatedEntries) {
			return;
		}

		// Collect keys to remove without allocating unless necessary:
		// most fields have no entries past the given date.
		List<Date>? keysToRemove = null;
		foreach (var key in DateToEntriesDict.Keys) {
			if (key > date) {
				(keysToRemove ??= []).Add(key);
			}
		}

		if (keysToRemove is null) {
			return;
		}

		foreach (var key in keysToRemove) {
			DateToEntriesDict.Remove(key);
		}
	}
	internal void AddEntryToHistory(Date? date, string keyword, object value);

	/// <summary>
	/// Removes all entries
	/// </summary>
	internal void RemoveAllEntries() {
		RemoveAllEntries(_ => true);
	}

	/// <summary>
	/// Removes all entries with values matching the predicate
	/// </summary>
	/// <param name="predicate"></param>
	internal int RemoveAllEntries(Func<object, bool> predicate) {
		int removed = 0;
		if (HasInitialEntries) {
			removed += InitialEntries.RemoveAll(kvp => predicate(kvp.Value));
		}
		if (HasDatedEntries) {
			foreach (var datedEntriesBlock in DateToEntriesDict) {
				removed += datedEntriesBlock.Value.RemoveAll(kvp => predicate(kvp.Value));
			}
		}

		return removed;
	}

	internal void RegisterKeywords(Parser parser, Date date);

	internal IEnumerable<KeyValuePair<string, object>> InitialEntriesForSerialization => InitialEntries;

	internal IHistoryField Clone();
}
