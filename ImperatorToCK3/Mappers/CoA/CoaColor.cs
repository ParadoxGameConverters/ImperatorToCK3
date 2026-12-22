using System;

namespace ImperatorToCK3.Mappers.CoA;

internal readonly record struct CoaColor(float R, float G, float B, bool IsHsv) {
	public (float H, float S, float V) ToHsv() {
		if (IsHsv) {
			return (R, G, B);
		}
		var r = R / 255f;
		var g = G / 255f;
		var b = B / 255f;
		var max = Math.Max(r, Math.Max(g, b));
		var min = Math.Min(r, Math.Min(g, b));
		var delta = max - min;
		float h = 0;
		if (delta > 0) {
			if (max == r) {
				h = ((g - b) / delta) % 6;
			} else if (max == g) {
				h = ((b - r) / delta) + 2;
			} else {
				h = ((r - g) / delta) + 4;
			}
			h /= 6;
			if (h < 0) {
				h += 1;
			}
		}
		var s = max == 0 ? 0 : delta / max;
		return (h, s, max);
	}
}
