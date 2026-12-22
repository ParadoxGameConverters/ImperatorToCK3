using ImperatorToCK3.CK3.Provinces;
using System.Text;

namespace ImperatorToCK3.Outputter;

internal static class ProvinceOutputter {
	public static void WriteProvince(StringBuilder sb, Province province, bool isCountyCapital) {
		// If the province is not a county capital, remove the "culture", "faith" and "rite" fields.
		if (!isCountyCapital) {
			province.History.Fields.Remove("culture");
			province.History.Fields.Remove("faith");
			province.History.Fields.Remove("rite");
		}
		
		var startLength = sb.Length;
		sb.AppendLine($"{province.Id}={{");
		if (!province.History.AppendSerialized(sb, "\t", withBraces: false)) {
			sb.Length = startLength;
			return;
		}
		sb.AppendLine("}");
	}
}