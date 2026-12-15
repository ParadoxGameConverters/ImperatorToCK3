using ImperatorToCK3.CommonUtils.Map;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Map;

public class ProvinceColorTests {
	[Theory]
	[InlineData(0, 0, 0, 0x000000u)]
	[InlineData(255, 255, 255, 0xFFFFFFu)]
	[InlineData(0x12, 0x34, 0x56, 0x123456u)]
	[InlineData(0x80, 0xFF, 0x01, 0x80FF01u)]
	public void PackAndUnpack_RoundTripRgbColors(int r, int g, int b, uint expectedPacked) {
		var color = new ProvinceColor((byte)r, (byte)g, (byte)b);

		Assert.Equal(expectedPacked, color.Pack());
		Assert.Equal(color, ProvinceColor.Unpack(expectedPacked));
		Assert.Equal(color, ProvinceColor.Unpack(color.Pack()));
	}
}
