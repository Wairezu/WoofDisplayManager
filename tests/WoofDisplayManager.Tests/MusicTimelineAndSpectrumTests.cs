using System.Buffers.Binary;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class MusicTimelineAndSpectrumTests
{
    [Fact]
    public void MediaSnapshot_Timeline_InterpolatesWhilePlayingFreezesWhenPausedAndClampsAtEndTime()
    {
        var t0 = new DateTimeOffset(2026, 12, 18, 18, 0, 0, TimeSpan.Zero);
        var duration = TimeSpan.FromSeconds(174); // 2:54

        var playing = new MediaSnapshot(
            HasActiveSession: true,
            IsPlaying: true,
            Title: "Track A",
            Artist: "Artist A",
            AlbumTitle: "MM Vol. 4",
            ThumbnailBytes: null,
            DominantColorHex: "#F4F738",
            TrackKey: "k1",
            SourceAppName: "Spotify",
            StartTime: TimeSpan.Zero,
            EndTime: duration,
            Position: TimeSpan.FromSeconds(151), // 2:31
            TimelineUpdatedUtc: t0);

        Assert.True(playing.HasValidTimeline);
        Assert.Equal("2:31", MediaSnapshot.FormatTrackTime(playing.GetCurrentPosition(t0)));
        Assert.Equal("2:54", MediaSnapshot.FormatTrackTime(playing.TotalDuration));

        // 10 seconds later while playing -> 2:41
        var atPlus10 = playing.GetCurrentPosition(t0.AddSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(161), atPlus10);
        Assert.Equal(161.0 / 174.0, playing.GetProgressFraction(t0.AddSeconds(10)), 3);

        // 60 seconds later while playing -> clamped strictly at EndTime (2:54)
        var atPlus60 = playing.GetCurrentPosition(t0.AddSeconds(60));
        Assert.Equal(duration, atPlus60);
        Assert.Equal(1.0, playing.GetProgressFraction(t0.AddSeconds(60)), 5);

        // Paused -> stays frozen on Position even 60s later
        var paused = playing with { IsPlaying = false };
        Assert.Equal(TimeSpan.FromSeconds(151), paused.GetCurrentPosition(t0.AddSeconds(60)));
        Assert.Equal(151.0 / 174.0, paused.GetProgressFraction(t0.AddSeconds(60)), 3);

        // Seek back to 0:42 -> immediately jumps to 0:42
        var seeked = playing with { Position = TimeSpan.FromSeconds(42), TimelineUpdatedUtc = t0.AddSeconds(15) };
        Assert.Equal(TimeSpan.FromSeconds(45), seeked.GetCurrentPosition(t0.AddSeconds(18)));
    }

    [Fact]
    public void MediaSnapshot_Timeline_HandlesMissingEndTimeAndFormatsHoursMinutesSeconds()
    {
        var noDuration = new MediaSnapshot(
            HasActiveSession: true,
            IsPlaying: true,
            Title: "Live Radio",
            Artist: "Stream",
            AlbumTitle: string.Empty,
            ThumbnailBytes: null,
            DominantColorHex: "#00F0FF",
            TrackKey: "live",
            EndTime: TimeSpan.Zero,
            Position: TimeSpan.FromSeconds(30),
            TimelineUpdatedUtc: DateTimeOffset.UtcNow);

        Assert.False(noDuration.HasValidTimeline);
        Assert.Equal(TimeSpan.Zero, noDuration.GetCurrentPosition(DateTimeOffset.UtcNow));
        Assert.Equal(0.0, noDuration.GetProgressFraction(DateTimeOffset.UtcNow));

        Assert.Equal("0:00", MediaSnapshot.FormatTrackTime(TimeSpan.Zero));
        Assert.Equal("0:07", MediaSnapshot.FormatTrackTime(TimeSpan.FromSeconds(7)));
        Assert.Equal("2:31", MediaSnapshot.FormatTrackTime(TimeSpan.FromSeconds(151)));
        Assert.Equal("1:05:09", MediaSnapshot.FormatTrackTime(new TimeSpan(1, 5, 9)));
    }

    [Fact]
    public void SpectrumAnalyzer_Pure100HzToneLightsLowBandsAnd6kHzToneLightsHighBands()
    {
        const int sampleRate = 48000;
        const int n = SpectrumAnalyzer.FftSize;

        // 1. Pure 100 Hz bass sine wave -> left (low) bands dominate
        var bassAnalyzer = new SpectrumAnalyzer(sampleRate);
        float[] bassSignal = GenerateSine(100f, sampleRate, n, amplitude: 0.5f);
        bassAnalyzer.PushMonoSamples(bassSignal, sampleRate);

        float[] bassBands = new float[SpectrumAnalyzer.BandCount];
        bassAnalyzer.CopyRawBands(bassBands);

        float bassLowMax = bassBands[0..4].Max();
        float bassHighMax = bassBands[9..14].Max();
        Assert.True(bassLowMax > 0.65f, $"Expected strong low-band response for 100 Hz, got {bassLowMax:0.000}");
        Assert.True(bassHighMax < 0.08f, $"Expected near-zero high-band response for 100 Hz, got {bassHighMax:0.000}");

        // 2. Pure 6000 Hz treble sine wave -> right (high) bands dominate
        var trebleAnalyzer = new SpectrumAnalyzer(sampleRate);
        float[] trebleSignal = GenerateSine(6000f, sampleRate, n, amplitude: 0.5f);
        trebleAnalyzer.PushMonoSamples(trebleSignal, sampleRate);

        float[] trebleBands = new float[SpectrumAnalyzer.BandCount];
        trebleAnalyzer.CopyRawBands(trebleBands);

        float trebleLowMax = trebleBands[0..4].Max();
        float trebleHighMax = trebleBands[10..14].Max();
        Assert.True(trebleHighMax > 0.65f, $"Expected strong high-band response for 6 kHz, got {trebleHighMax:0.000}");
        Assert.True(trebleLowMax < 0.08f, $"Expected near-zero low-band response for 6 kHz, got {trebleLowMax:0.000}");
    }

    [Fact]
    public void SpectrumAnalyzer_SilenceZeroesAllBandsAndPauseDecaysSmoothly()
    {
        const int sampleRate = 48000;
        var analyzer = new SpectrumAnalyzer(sampleRate);

        // Feed pure silence -> all 14 raw & smoothed bands must be 0
        float[] silence = new float[SpectrumAnalyzer.FftSize];
        analyzer.PushMonoSamples(silence, sampleRate);

        float[] bands = new float[SpectrumAnalyzer.BandCount];
        analyzer.CopyRawBands(bands);
        Assert.All(bands, v => Assert.Equal(0f, v));

        // Feed stereo interleaved float 200 Hz signal -> smoothed bands rise
        float[] mono = GenerateSine(200f, sampleRate, SpectrumAnalyzer.FftSize, amplitude: 0.4f);
        float[] stereo = new float[mono.Length * 2];
        for (int i = 0; i < mono.Length; i++)
        {
            stereo[i * 2] = mono[i];
            stereo[i * 2 + 1] = mono[i];
        }
        analyzer.PushPcmFloatInterleaved(stereo, channels: 2, sampleRate);

        analyzer.CopySmoothedBands(bands, isAudioActive: true, dtSeconds: 0.06f);
        float peakActive = bands.Max();
        Assert.True(peakActive > 0.4f, $"Expected smoothed bars to rise on active audio, got {peakActive:0.000}");

        // Pause -> repeated frames decay smoothly all the way back to 0
        for (int step = 0; step < 30; step++)
            analyzer.CopySmoothedBands(bands, isAudioActive: false, dtSeconds: 0.06f);

        Assert.All(bands, v => Assert.True(v < 0.02f, $"Expected bars to settle to rest on pause, got {v:0.000}"));
    }

    [Fact]
    public void SpectrumAnalyzer_Pcm16Fallback_DetectsFrequencyAccurately()
    {
        const int sampleRate = 48000;
        var analyzer = new SpectrumAnalyzer(sampleRate);
        float[] mono = GenerateSine(4000f, sampleRate, SpectrumAnalyzer.FftSize, amplitude: 0.5f);

        byte[] pcm16Stereo = new byte[mono.Length * 4];
        for (int i = 0; i < mono.Length; i++)
        {
            short s = (short)Math.Clamp(mono[i] * 32767f, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(pcm16Stereo.AsSpan(i * 4, 2), s);
            BinaryPrimitives.WriteInt16LittleEndian(pcm16Stereo.AsSpan(i * 4 + 2, 2), s);
        }

        analyzer.PushPcm16Interleaved(pcm16Stereo, channels: 2, sampleRate);

        float[] bands = new float[SpectrumAnalyzer.BandCount];
        analyzer.CopyRawBands(bands);
        Assert.True(bands[9..13].Max() > 0.6f);
        Assert.True(bands[0..4].Max() < 0.08f);
    }

    [Theory]
    [InlineData(LcdThemeStyle.CleanModern)]
    [InlineData(LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData(LcdThemeStyle.AncientRome)]
    [InlineData(LcdThemeStyle.Western)]
    [InlineData(LcdThemeStyle.ComicBook)]
    [InlineData(LcdThemeStyle.Pompompurin)]
    [InlineData(LcdThemeStyle.Retro8Bit)]
    public void LcdFrameRenderer_MusicPresets_RenderRealTimelineAndPauseStopsAnimation(LcdThemeStyle style)
    {
        var t0 = new DateTimeOffset(2026, 12, 18, 18, 30, 0, TimeSpan.Zero);
        var currentNow = t0;
        var media = new MediaSnapshot(
            HasActiveSession: true,
            IsPlaying: true,
            Title: "Midnight City",
            Artist: "M83",
            AlbumTitle: "MM Vol. 4",
            ThumbnailBytes: null,
            DominantColorHex: "#FF2A85",
            TrackKey: "M83|Midnight City|MM Vol. 4",
            SourceAppName: "Spotify",
            StartTime: TimeSpan.Zero,
            EndTime: TimeSpan.FromSeconds(174),
            Position: TimeSpan.FromSeconds(25),
            TimelineUpdatedUtc: t0);

        float[] testSpectrum = [0.9f, 0.8f, 0.7f, 0.5f, 0.6f, 0.4f, 0.8f, 0.5f, 0.3f, 0.6f, 0.4f, 0.2f, 0.5f, 0.3f];

        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = style;

        using var renderer = new LcdFrameRenderer(
            () => HardwareSnapshot.Empty,
            () => FpsSnapshot.Empty,
            () => media,
            () => WeatherSnapshot.Empty("Roma"),
            spectrumProvider: (dest, active, _) =>
            {
                if (active)
                    testSpectrum.AsSpan(0, Math.Min(dest.Length, testSpectrum.Length)).CopyTo(dest);
                else
                    dest.Clear();
            },
            utcNowProvider: () => currentNow);

        using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bmp);

        // Render playing at 0:25 -> animated must be true
        bool animPlay = renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(1));
        byte[] frameEarly = bmp.Bytes;
        Assert.True(animPlay);

        // Advance clock by 120s -> real progress bar advances visibly (2:25 / 2:54)
        currentNow = t0.AddSeconds(120);
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(1));
        byte[] frameLate = bmp.Bytes;
        Assert.NotEqual(frameEarly, frameLate);

        // Pause -> animated must drop to false so DisplayService drops to 1 FPS
        media = media with { IsPlaying = false };
        bool animPaused = renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(2));
        Assert.False(animPaused);
    }

    private static float[] GenerateSine(float freqHz, int sampleRate, int count, float amplitude)
    {
        var buffer = new float[count];
        float phaseStep = 2f * MathF.PI * freqHz / sampleRate;
        for (int i = 0; i < count; i++)
            buffer[i] = amplitude * MathF.Sin(i * phaseStep);
        return buffer;
    }
}
