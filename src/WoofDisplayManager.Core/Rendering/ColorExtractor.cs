using SkiaSharp;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Extracts a vivid dominant color from album artwork for LCD accents and OpenRGB Spotify Sync.
/// </summary>
public static class ColorExtractor
{
    public static SKColor ExtractDominantColor(ReadOnlySpan<byte> imageBytes, SKColor fallback)
    {
        if (imageBytes.IsEmpty)
            return fallback;

        try
        {
            using var bitmap = SKBitmap.Decode(imageBytes);
            return bitmap is not null ? ExtractDominantColor(bitmap, fallback) : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static SKColor ExtractDominantColor(SKBitmap source, SKColor fallback)
    {
        const int sampleSize = 24;
        var info = new SKImageInfo(sampleSize, sampleSize, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var small = new SKBitmap(info);
        if (!source.ScalePixels(small, SKSamplingOptions.Default))
            return fallback;

        // Quantize hue into 24 buckets weighted by saturation and pleasant luminance
        Span<double> bucketWeight = stackalloc double[24];
        Span<double> bucketR = stackalloc double[24];
        Span<double> bucketG = stackalloc double[24];
        Span<double> bucketB = stackalloc double[24];

        double totalR = 0, totalG = 0, totalB = 0, totalCount = 0;

        for (int y = 0; y < sampleSize; y++)
        {
            for (int x = 0; x < sampleSize; x++)
            {
                var c = small.GetPixel(x, y);
                if (c.Alpha < 128)
                    continue;

                c.ToHsv(out float h, out float s, out float v);
                totalR += c.Red;
                totalG += c.Green;
                totalB += c.Blue;
                totalCount++;

                // Skip near-black, near-white, and desaturated grays when seeking vibrant color
                if (s < 18f || v < 20f)
                    continue;

                int bucket = Math.Clamp((int)(h / 15f) % 24, 0, 23);
                double satNorm = s / 100.0;
                double valNorm = v / 100.0;
                double weight = (satNorm * satNorm) * (0.4 + 0.6 * valNorm);

                bucketWeight[bucket] += weight;
                bucketR[bucket] += c.Red * weight;
                bucketG[bucket] += c.Green * weight;
                bucketB[bucket] += c.Blue * weight;
            }
        }

        int bestBucket = -1;
        double bestWeight = 0;
        for (int i = 0; i < 24; i++)
        {
            if (bucketWeight[i] > bestWeight)
            {
                bestWeight = bucketWeight[i];
                bestBucket = i;
            }
        }

        if (bestBucket >= 0 && bestWeight > 0.01)
        {
            byte r = (byte)Math.Clamp(bucketR[bestBucket] / bestWeight, 0, 255);
            byte g = (byte)Math.Clamp(bucketG[bestBucket] / bestWeight, 0, 255);
            byte b = (byte)Math.Clamp(bucketB[bestBucket] / bestWeight, 0, 255);
            return BoostForLedAndUi(new SKColor(r, g, b));
        }

        if (totalCount > 0)
        {
            return new SKColor(
                (byte)Math.Clamp(totalR / totalCount, 0, 255),
                (byte)Math.Clamp(totalG / totalCount, 0, 255),
                (byte)Math.Clamp(totalB / totalCount, 0, 255));
        }

        return fallback;
    }

    private static SKColor BoostForLedAndUi(SKColor color)
    {
        color.ToHsv(out float h, out float s, out float v);
        s = Math.Clamp(s * 1.15f, 35f, 100f);
        v = Math.Clamp(v < 55f ? 75f : v, 55f, 100f);
        return SKColor.FromHsv(h, s, v);
    }

    public static string ToHex(SKColor color) => $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
}
