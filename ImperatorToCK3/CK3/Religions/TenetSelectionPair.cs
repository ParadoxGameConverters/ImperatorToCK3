using System.Text;

namespace ImperatorToCK3.CK3.Religions;

/// <summary>
/// A conditional tenet choice used by CK3 1.20+ faiths and rites.
/// </summary>
internal sealed record TenetSelectionPair(string? RequiresDlcFlag, string Tenet, string? FallbackTenet) {
	public void AppendSerialized(StringBuilder sb, string indent) {
		sb.Append(indent).AppendLine("tenet_selection_pair = {");
		var innerIndent = indent + '\t';
		if (RequiresDlcFlag is not null) {
			sb.Append(innerIndent).AppendLine($"requires_dlc_flag = {RequiresDlcFlag}");
		}
		sb.Append(innerIndent).AppendLine($"tenet = {Tenet}");
		if (FallbackTenet is not null) {
			sb.Append(innerIndent).AppendLine($"fallback_tenet = {FallbackTenet}");
		}
		sb.Append(indent).AppendLine("}");
	}
}
