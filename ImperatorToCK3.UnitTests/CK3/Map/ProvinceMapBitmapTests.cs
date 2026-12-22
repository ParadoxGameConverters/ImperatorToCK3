using ImageMagick;
using ImperatorToCK3.CommonUtils.Map;
using System;
using System.IO;
using Xunit;

namespace ImperatorToCK3.UnitTests.CK3.Map;

public class ProvinceMapBitmapTests {
	private static string CreateTempDir(string name) {
		var dir = Path.Combine(Path.GetTempPath(), "ImperatorToCK3_UnitTests", "ProvinceMapBitmap", name, Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		return dir;
	}

	private static void TryDeleteDir(string dir) {
		try {
			if (Directory.Exists(dir)) {
				Directory.Delete(dir, recursive: true);
			}
		} catch {
			// Best-effort cleanup only.
		}
	}

	private static string WriteRgbPng(string dir, int width, int height, byte[] rgb) {
		var path = Path.Combine(dir, "provinces.png");
		using var image = new MagickImage();
		image.ReadPixels(rgb, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, PixelMapping.RGB));
		image.Write(path, MagickFormat.Png);
		return path;
	}

	[Fact]
	public void Load_ReadsExactRgbValuesFromPng() {
		var dir = CreateTempDir("exact_rgb");
		try {
			// Enough distinct colors to force a palette larger than any single-channel shortcut.
			byte[] rgb = [
				255, 0, 0, 0, 255, 0, 0, 0, 255,
				10, 20, 30, 200, 100, 50, 1, 2, 3
			];
			var pngPath = WriteRgbPng(dir, 3, 2, rgb);

			var bitmap = ProvinceMapBitmap.Load(pngPath);

			Assert.Equal(3, bitmap.Width);
			Assert.Equal(2, bitmap.Height);
			Assert.Equal(new byte[] { 255, 0, 0 }, bitmap.GetRow(0)[..3].ToArray());
			Assert.Equal(new ProvinceColor(255, 0, 0), bitmap.GetColor(0, 0));
			Assert.Equal(new ProvinceColor(0, 255, 0), bitmap.GetColor(1, 0));
			Assert.Equal(new ProvinceColor(0, 0, 255), bitmap.GetColor(2, 0));
			Assert.Equal(new ProvinceColor(10, 20, 30), bitmap.GetColor(0, 1));
			Assert.Equal(new ProvinceColor(200, 100, 50), bitmap.GetColor(1, 1));
			Assert.Equal(new ProvinceColor(1, 2, 3), bitmap.GetColor(2, 1));
		} finally {
			TryDeleteDir(dir);
		}
	}

	[Fact]
	public void Load_ExpandsPalettePng() {
		// This fixture is stored as an indexed PNG (colorType=3).
		const string pngPath = "TestFiles/MapData/CK3_all_prov_defs/game/map_data/provinces.png";

		var bitmap = ProvinceMapBitmap.Load(pngPath);

		Assert.Equal(170, bitmap.Width);
		Assert.Equal(105, bitmap.Height);
		// A dark grey circle is drawn on the map, it is not present in definition.csv.
		Assert.Contains(new ProvinceColor(30, 30, 30), EnumerateColors(bitmap));
	}

	[Fact]
	public void GetRow_ReturnsThreeBytesPerPixel() {
		byte[] rgb = [
			1, 2, 3, 4, 5, 6,
			7, 8, 9, 10, 11, 12
		];
		var bitmap = ProvinceMapBitmap.FromRgb(2, 2, rgb);

		Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, bitmap.GetRow(0).ToArray());
		Assert.Equal(new byte[] { 7, 8, 9, 10, 11, 12 }, bitmap.GetRow(1).ToArray());
		Assert.Equal(new ProvinceColor(10, 11, 12), bitmap.GetColor(1, 1));
	}

	[Fact]
	public void FromRgb_ThrowsOnWrongByteCount() {
		Assert.Throws<ArgumentException>(() => ProvinceMapBitmap.FromRgb(2, 2, new byte[3]));
	}

	[Fact]
	public void GetColor_ThrowsOnOutOfBoundsCoordinates() {
		var bitmap = ProvinceMapBitmap.FromRgb(2, 2, new byte[12]);

		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.GetColor(-1, 0));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.GetColor(2, 0));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.GetColor(0, -1));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.GetColor(0, 2));
	}

	[Fact]
	public void GetRgbBytes_ReturnsBackingBuffer() {
		byte[] rgb = [1, 2, 3, 4, 5, 6];
		var bitmap = ProvinceMapBitmap.FromRgb(2, 1, rgb);

		Assert.Same(rgb, bitmap.GetRgbBytes());
	}

	[Theory]
	[InlineData(7, 5, 4, 3, 3, 2)]
	[InlineData(3, 2, 5, 4, 4, 3)]
	public void SampleNearest_MatchesMagickPointResizeAndTopLeftCrop(
		int sourceWidth,
		int sourceHeight,
		int scaledWidth,
		int scaledHeight,
		int cropWidth,
		int cropHeight
	) {
		var rgb = new byte[sourceWidth * sourceHeight * 3];
		for (var y = 0; y < sourceHeight; ++y) {
			for (var x = 0; x < sourceWidth; ++x) {
				var offset = ((y * sourceWidth) + x) * 3;
				rgb[offset] = (byte)((x * 37) + (y * 11));
				rgb[offset + 1] = (byte)((x * 17) + (y * 53));
				rgb[offset + 2] = (byte)((x * 71) + (y * 23));
			}
		}
		var bitmap = ProvinceMapBitmap.FromRgb(sourceWidth, sourceHeight, rgb);

		var sampled = bitmap.SampleNearest(scaledWidth, scaledHeight, cropWidth, cropHeight);

		using var referenceImage = new MagickImage();
		referenceImage.ReadPixels(rgb, new PixelReadSettings((uint)sourceWidth, (uint)sourceHeight, StorageType.Char, PixelMapping.RGB));
		referenceImage.Resize(
			new MagickGeometry((uint)scaledWidth, (uint)scaledHeight) { IgnoreAspectRatio = true },
			FilterType.Point
		);
		referenceImage.Crop((uint)cropWidth, (uint)cropHeight);
		referenceImage.ResetPage();
		using var referencePixels = referenceImage.GetPixels();
		var expectedRgb = referencePixels.ToByteArray(PixelMapping.RGB)!;

		Assert.Equal(cropWidth, sampled.Width);
		Assert.Equal(cropHeight, sampled.Height);
		Assert.Equal(expectedRgb, sampled.GetRgbBytes());
	}

	[Fact]
	public void SampleNearest_ThrowsOnInvalidArguments() {
		var bitmap = ProvinceMapBitmap.FromRgb(2, 2, new byte[12]);

		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.SampleNearest(0, 1, 1, 1));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.SampleNearest(1, 0, 1, 1));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.SampleNearest(2, 2, -1, 2));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.SampleNearest(2, 2, 3, 2));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.SampleNearest(2, 2, 2, -1));
		Assert.Throws<ArgumentOutOfRangeException>(() => bitmap.SampleNearest(2, 2, 2, 3));
	}

	[Fact]
	public void SampleNearest_WithZeroCropDimensionReturnsEmptyBitmap() {
		var bitmap = ProvinceMapBitmap.FromRgb(2, 2, new byte[12]);

		var sampled = bitmap.SampleNearest(2, 2, 0, 2);

		Assert.Equal(0, sampled.Width);
		Assert.Equal(2, sampled.Height);
		Assert.Empty(sampled.GetRgbBytes());
	}

	private static System.Collections.Generic.IEnumerable<ProvinceColor> EnumerateColors(ProvinceMapBitmap bitmap) {
		for (var y = 0; y < bitmap.Height; ++y) {
			for (var x = 0; x < bitmap.Width; ++x) {
				yield return bitmap.GetColor(x, y);
			}
		}
	}
}
