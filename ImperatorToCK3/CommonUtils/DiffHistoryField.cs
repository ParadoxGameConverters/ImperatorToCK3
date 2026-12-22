using commonItems;
using commonItems.Collections;
using System.Collections.Generic;

namespace ImperatorToCK3.CommonUtils;

internal sealed class DiffHistoryField : IHistoryField {
	public string Id { get; }

	private List<KeyValuePair<string, object>>? initialEntries;
	// Lazily allocated: most fields never get entries, and one history object
	// is created per character/province/title during conversion.
	public List<KeyValuePair<string, object>> InitialEntries => initialEntries ??= [];

	private SortedDictionary<Date, List<KeyValuePair<string, object>>>? dateToEntriesDict;
	public SortedDictionary<Date, List<KeyValuePair<string, object>>> DateToEntriesDict => dateToEntriesDict ??= [];

	public bool HasInitialEntries => initialEntries is { Count: > 0 };
	public bool HasDatedEntries => dateToEntriesDict is { Count: > 0 };

	private readonly OrderedSet<string> insertKeywords;
	private readonly OrderedSet<string> removeKeywords;

	public DiffHistoryField(string fieldName, OrderedSet<string> insertKeywords, OrderedSet<string> removeKeywords) {
		Id = fieldName;
		this.insertKeywords = insertKeywords;
		this.removeKeywords = removeKeywords;
	}
	private DiffHistoryField(DiffHistoryField baseField) {
		Id = baseField.Id;
		insertKeywords = new OrderedSet<string>(baseField.insertKeywords);
		removeKeywords = new OrderedSet<string>(baseField.removeKeywords);
		// Copy from the backing fields (not the lazy properties) so cloning
		// an empty field allocates nothing on either instance.
		if (baseField.initialEntries is { Count: > 0 } sourceInitialEntries) {
			initialEntries = new List<KeyValuePair<string, object>>(sourceInitialEntries);
		}
		if (baseField.dateToEntriesDict is { Count: > 0 } sourceDatedEntries) {
			dateToEntriesDict = new SortedDictionary<Date, List<KeyValuePair<string, object>>>();
			foreach (var (date, entries) in sourceDatedEntries) {
				dateToEntriesDict[date] = new List<KeyValuePair<string, object>>(entries);
			}
		}
	}

	private void AddOrRemoveToValueSet(OrderedSet<object> valueSet, string keyword, object value) {
		if (insertKeywords.Contains(keyword)) {
			valueSet.Add(value);
		} else if (removeKeywords.Contains(keyword)) {
			valueSet.Remove(value);
		} else {
			Logger.Warn($"Keyword {keyword} is not an insert or remove keyword for field {Id}!");
		}
	}

	public object? GetValue(Date? date) {
		var toReturn = new OrderedSet<object>();
		if (initialEntries is { Count: > 0 }) {
			foreach (var (keyword, value) in initialEntries) {
				AddOrRemoveToValueSet(toReturn, keyword, value);
			}
		}

		if (date is null || dateToEntriesDict is not { Count: > 0 }) {
			return toReturn;
		}

		foreach (var (entriesDate, entries) in dateToEntriesDict) {
			if (entriesDate > date) {
				break;
			}
			foreach (var (keyword, value) in entries) {
				AddOrRemoveToValueSet(toReturn, keyword, value);
			}
		}

		return toReturn;
	}

	public void AddEntryToHistory(Date? date, string keyword, object value) {
		if (insertKeywords.Contains(keyword) || removeKeywords.Contains(keyword)) {
			var newEntry = new KeyValuePair<string, object>(keyword, value);

			if (date is null) {
				InitialEntries.Add(newEntry);
			} else {
				if (DateToEntriesDict.TryGetValue(date.Value, out var entriesList)) {
					entriesList.Add(newEntry);
				} else {
					DateToEntriesDict.Add(date.Value, [newEntry]);
				}
			}
		} else {
			Logger.Warn($"Keyword {keyword} is not an insert or remove keyword for field {Id}!");
		}
	}

	public void RegisterKeywords(Parser parser, Date date) {
		foreach (var keyword in insertKeywords) {
			parser.RegisterKeyword(keyword, reader => {
				var valueStr = reader.GetString();
				// If valueStr is the question sign from the "?=" operator, get another string.
				if (valueStr == "?") {
					valueStr = reader.GetString();
				}
				var value = HistoryFactory.GetValue(valueStr);
				AddEntryToHistory(date, keyword, value);
			});
		}
		foreach (var keyword in removeKeywords) {
			parser.RegisterKeyword(keyword, reader => {
				var valueStr = reader.GetString();
				// If valueStr is the question sign from the "?=" operator, get another string.
				if (valueStr == "?") {
					valueStr = reader.GetString();
				}
				var value = HistoryFactory.GetValue(valueStr);
				AddEntryToHistory(date, keyword, value);
			});
		}
	}

	public IEnumerable<KeyValuePair<string, object>> InitialEntriesForSerialization =>
		initialEntries ?? [];

	public IHistoryField Clone() => new DiffHistoryField(this);
}