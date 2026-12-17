using SkiaSharp;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Memory-efficient static image and animated GIF decoder/player.
/// Pre-scales frames to 320x240 RGB565 (half the RAM of BGRA8888) and preserves original GIF frame timings.
/// </summary>
public sealed class GifFramePlayer : IDisposable
{
    private const int MaxFrames = 90;

    private readonly object _lock = new();
    private readonly List<(SKBitmap Frame, int DurationMs)> _frames = new();
    private string? _loadedPath;
    private int _targetWidth;
    private int _targetHeight;
    private long _totalDurationMs;
    private bool _disposed;

    public bool IsAnimated
    {
        get
        {
            lock (_lock) return _frames.Count > 1;
        }
    }

    public bool HasImage
    {
        get
        {
            lock (_lock) return _frames.Count > 0;
        }
    }

    public void EnsureLoaded(string? filePath, int targetWidth, int targetHeight)
    {
        lock (_lock)
        {
            if (string.Equals(_loadedPath, filePath, StringComparison.OrdinalIgnoreCase)
                && _targetWidth == targetWidth
                && _targetHeight == targetHeight)
            {
                return;
            }

            ClearFramesUnlocked();
            _loadedPath = filePath;
            _targetWidth = targetWidth;
            _targetHeight = targetHeight;

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return;

            try
            {
                using var stream = File.OpenRead(filePath);
                using var codec = SKCodec.Create(stream);
                if (codec is null)
                    return;

                int frameCount = Math.Max(1, codec.FrameCount);
                if (frameCount == 1)
                {
                    using var decoded = SKBitmap.Decode(codec);
                    if (decoded is not null)
                    {
                        _frames.Add((ScaleAspectFillRgb565(decoded, targetWidth, targetHeight), 1000));
                        _totalDurationMs = 1000;
                    }
                    return;
                }

                // Multi-frame GIF / WebP animation decoding with proper frame composition
                var info = codec.Info.WithColorType(SKColorType.Bgra8888).WithAlphaType(SKAlphaType.Premul);
                using var composite = new SKBitmap(info);
                using var frameScratch = new SKBitmap(info);
                using var compCanvas = new SKCanvas(composite);
                compCanvas.Clear(SKColors.Transparent);

                int step = frameCount > MaxFrames ? (int)Math.Ceiling((double)frameCount / MaxFrames) : 1;
                var frameInfos = codec.FrameInfo;
                long totalMs = 0;

                for (int i = 0; i < frameCount; i++)
                {
                    var options = new SKCodecOptions(i);
                    var fi = i < frameInfos.Length ? frameInfos[i] : default;

                    if (fi.RequiredFrame >= 0 && fi.RequiredFrame < i)
                    {
                        options = new SKCodecOptions(i, fi.RequiredFrame);
                    }

                    // Decode frame into scratch and composite onto full canvas
                    if (codec.GetPixels(info, frameScratch.GetPixels(), options) is SKCodecResult.Success or SKCodecResult.IncompleteInput)
                    {
                        if (fi.DisposalMethod == SKCodecAnimationDisposalMethod.RestoreBackgroundColor)
                        {
                            compCanvas.Clear(SKColors.Transparent);
                        }

                        compCanvas.DrawBitmap(frameScratch, 0, 0);

                        if (i % step == 0 && _frames.Count < MaxFrames)
                        {
                            int dur = fi.Duration > 0 ? fi.Duration : 66;
                            dur = Math.Clamp(dur * step, 33, 2000);
                            _frames.Add((ScaleAspectFillRgb565(composite, targetWidth, targetHeight), dur));
                            totalMs += dur;
                        }
                    }
                }

                _totalDurationMs = Math.Max(1, totalMs);
            }
            catch
            {
                ClearFramesUnlocked();
            }
        }
    }

    public SKBitmap? GetFrameAt(TimeSpan elapsed)
    {
        lock (_lock)
        {
            if (_frames.Count == 0)
                return null;

            if (_frames.Count == 1)
                return _frames[0].Frame;

            long pos = ((long)elapsed.TotalMilliseconds) % _totalDurationMs;
            long accum = 0;
            for (int i = 0; i < _frames.Count; i++)
            {
                accum += _frames[i].DurationMs;
                if (pos < accum)
                    return _frames[i].Frame;
            }

            return _frames[^1].Frame;
        }
    }

    private static SKBitmap ScaleAspectFillRgb565(SKBitmap source, int targetW, int targetH)
    {
        var dest = new SKBitmap(new SKImageInfo(targetW, targetH, SKColorType.Rgb565, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(dest);
        canvas.Clear(SKColors.Black);

        float scale = Math.Max((float)targetW / source.Width, (float)targetH / source.Height);
        float drawW = source.Width * scale;
        float drawH = source.Height * scale;
        float x = (targetW - drawW) * 0.5f;
        float y = (targetH - drawH) * 0.5f;

        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect(x, y, x + drawW, y + drawH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return dest;
    }

    private void ClearFramesUnlocked()
    {
        foreach (var (frame, _) in _frames)
            frame.Dispose();
        _frames.Clear();
        _totalDurationMs = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        lock (_lock)
        {
            ClearFramesUnlocked();
        }
    }
}
