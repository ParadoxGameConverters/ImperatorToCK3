using System.Runtime.InteropServices;

namespace ImperatorToCK3.CommonUtils.Map;

/// <summary>
/// An 8-bit RGB color, as used in province definition files and the provinces bitmap.
/// </summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct ProvinceColor(byte R, byte G, byte B) {
	internal uint Pack() {
		return ((uint)R << 16) | ((uint)G << 8) | B;
	}

	internal static ProvinceColor Unpack(uint packedColor) {
		return new ProvinceColor(
			(byte)((packedColor >> 16) & 0xFF),
			(byte)((packedColor >> 8) & 0xFF),
			(byte)(packedColor & 0xFF)
		);
	}

	public override string ToString() {
		return $"({R}, {G}, {B})";
	}
}
