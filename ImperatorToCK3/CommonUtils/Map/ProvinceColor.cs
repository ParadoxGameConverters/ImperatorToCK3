using System.Runtime.InteropServices;

namespace ImperatorToCK3.CommonUtils.Map;

/// <summary>
/// An 8-bit RGB color, as used in province definition files and the provinces bitmap.
/// </summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct ProvinceColor(byte R, byte G, byte B) {
	public override string ToString() {
		return $"({R}, {G}, {B})";
	}
}
