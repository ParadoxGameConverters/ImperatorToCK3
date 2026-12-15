using ImageMagick;
using System;

namespace ImperatorToCK3.CommonUtils.Map;

/// <summary>
/// The provinces bitmap decoded to 8-bit RGB pixels, three bytes per pixel in row-major order.
/// </summary>
internal sealed class ProvinceMapBitmap {
	internal const int BytesPerPixel = 3;

	private readonly byte[] rgb;

	internal int Width { get; }
	internal int Height { get; }

	private ProvinceMapBitmap(int width, int height, byte[] rgbBytes) {
		Width = width;
		Height = height;
		rgb = rgbBytes;
	}

	internal static ProvinceMapBitmap Load(string path) {
		using var image = new MagickImage(path);
		var width = checked((int)image.Width);
		var height = checked((int)image.Height);
		using var pixels = image.GetPixels();
		// ToByteArray lets ImageMagick expand palettes and handle any number of source channels,
		// so the layout of the returned buffer does not depend on the image's internal representation.
		var rgbBytes = pixels.ToByteArray(PixelMapping.RGB)
			?? throw new InvalidOperationException($"Could not read pixels from {path}.");
		return new ProvinceMapBitmap(width, height, rgbBytes);
	}

	internal static ProvinceMapBitmap FromRgb(int width, int height, byte[] rgb) {
		if (rgb.Length != width * height * BytesPerPixel) {
			throw new ArgumentException(
				$"Expected {width * height * BytesPerPixel} bytes for a {width}x{height} bitmap, got {rgb.Length}.",
				nameof(rgb)
			);
		}
		return new ProvinceMapBitmap(width, height, rgb);
	}

	internal byte[] GetRgbBytes() {
		return rgb;
	}

	internal ProvinceColor GetColor(int x, int y) {
		if (x < 0 || x >= Width) {
			throw new ArgumentOutOfRangeException(nameof(x), x, $"X must be between 0 and {Width - 1}.");
		}
		if (y < 0 || y >= Height) {
			throw new ArgumentOutOfRangeException(nameof(y), y, $"Y must be between 0 and {Height - 1}.");
		}

		var offset = ((y * Width) + x) * BytesPerPixel;
		return new ProvinceColor(rgb[offset], rgb[offset + 1], rgb[offset + 2]);
	}

	internal ReadOnlySpan<byte> GetRow(int y) {
		if (y < 0 || y >= Height) {
			throw new ArgumentOutOfRangeException(nameof(y), y, $"Y must be between 0 and {Height - 1}.");
		}

		return rgb.AsSpan(y * Width * BytesPerPixel, Width * BytesPerPixel);
	}

	/// <summary>
	/// Resizes the bitmap to <paramref name="scaledWidth"/> x <paramref name="scaledHeight"/> using
	/// nearest-neighbor sampling (matching ImageMagick's Point filter) and keeps the top-left
	/// <paramref name="cropWidth"/> x <paramref name="cropHeight"/> region.
	/// </summary>
	internal ProvinceMapBitmap SampleNearest(int scaledWidth, int scaledHeight, int cropWidth, int cropHeight) {
		if (scaledWidth <= 0) {
			throw new ArgumentOutOfRangeException(nameof(scaledWidth), scaledWidth, "Scaled width must be positive.");
		}
		if (scaledHeight <= 0) {
			throw new ArgumentOutOfRangeException(nameof(scaledHeight), scaledHeight, "Scaled height must be positive.");
		}
		if (cropWidth < 0 || cropWidth > scaledWidth) {
			throw new ArgumentOutOfRangeException(nameof(cropWidth), cropWidth, $"Crop width must be between 0 and {scaledWidth}.");
		}
		if (cropHeight < 0 || cropHeight > scaledHeight) {
			throw new ArgumentOutOfRangeException(nameof(cropHeight), cropHeight, $"Crop height must be between 0 and {scaledHeight}.");
		}

		var result = new byte[cropWidth * cropHeight * BytesPerPixel];
		if (cropWidth == 0 || cropHeight == 0) {
			return FromRgb(cropWidth, cropHeight, result);
		}

		var sourceXOffsets = new int[cropWidth];
		for (var x = 0; x < cropWidth; ++x) {
			var sourceX = (int)((((2L * x) + 1) * Width) / (2L * scaledWidth));
			if (sourceX >= Width) {
				sourceX = Width - 1;
			}
			sourceXOffsets[x] = sourceX * BytesPerPixel;
		}

		var destRowOffset = 0;
		for (var y = 0; y < cropHeight; ++y) {
			var sourceY = (int)((((2L * y) + 1) * Height) / (2L * scaledHeight));
			if (sourceY >= Height) {
				sourceY = Height - 1;
			}
			var sourceRowOffset = sourceY * Width * BytesPerPixel;
			var destOffset = destRowOffset;
			for (var x = 0; x < cropWidth; ++x) {
				var sourceOffset = sourceRowOffset + sourceXOffsets[x];
				result[destOffset] = rgb[sourceOffset];
				result[destOffset + 1] = rgb[sourceOffset + 1];
				result[destOffset + 2] = rgb[sourceOffset + 2];
				destOffset += BytesPerPixel;
			}
			destRowOffset += cropWidth * BytesPerPixel;
		}

		return FromRgb(cropWidth, cropHeight, result);
	}
}
