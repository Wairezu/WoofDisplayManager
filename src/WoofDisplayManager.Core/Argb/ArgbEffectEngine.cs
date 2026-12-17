using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Argb;

/// <summary>
/// Pure ARGB lighting effect evaluator supporting Static, Breathing, Rainbow, Off,
/// Temperature Reactive (Blue -> Green -> Amber -> Red), and Spotify/SMTC Music Sync with smooth color interpolation.
/// </summary>
public sealed class ArgbEffectEngine
{
    private Rgb24 _smoothedMusicColor = new(0x00, 0xD4, 0xFF);
    private bool _musicInitialized;

    public Rgb24 ComputeBaseColor(
        ArgbEffectMode effect,
        string staticColorHex,
        int brightnessPercent,
        int speed,
        float temperatureC,
        float tempColdC,
        float tempWarmC,
        float tempHotC,
        string mediaDominantHex,
        double elapsedSeconds,
        double deltaSeconds)
    {
        var baseStatic = Rgb24.FromHex(staticColorHex, new Rgb24(0x00, 0xD4, 0xFF));

        Rgb24 raw = effect switch
        {
            ArgbEffectMode.Off => Rgb24.Black,
            ArgbEffectMode.Static => baseStatic,
            ArgbEffectMode.Breathing => ComputeBreathing(baseStatic, speed, elapsedSeconds),
            ArgbEffectMode.Rainbow => HsvToRgb((float)((elapsedSeconds * (15.0 + speed * 1.4)) % 360.0), 1f, 1f),
            ArgbEffectMode.TemperatureReactive => ComputeThermalColor(temperatureC, tempColdC, tempWarmC, tempHotC),
            ArgbEffectMode.MusicSync => ComputeSmoothedMusicColor(mediaDominantHex, deltaSeconds),
            _ => baseStatic
        };

        return raw.WithBrightness(brightnessPercent);
    }

    public void FillDeviceLedBuffer(
        Span<Rgb24> leds,
        ArgbEffectMode effect,
        string staticColorHex,
        int brightnessPercent,
        int speed,
        float temperatureC,
        float tempColdC,
        float tempWarmC,
        float tempHotC,
        string mediaDominantHex,
        double elapsedSeconds,
        double deltaSeconds)
    {
        if (effect == ArgbEffectMode.Rainbow && leds.Length > 1)
        {
            double baseHue = (elapsedSeconds * (15.0 + speed * 1.4)) % 360.0;
            for (int i = 0; i < leds.Length; i++)
            {
                float hue = (float)((baseHue + i * (180.0 / Math.Max(8, leds.Length))) % 360.0);
                leds[i] = HsvToRgb(hue, 1f, 1f).WithBrightness(brightnessPercent);
            }
            return;
        }

        var solid = ComputeBaseColor(
            effect, staticColorHex, brightnessPercent, speed,
            temperatureC, tempColdC, tempWarmC, tempHotC,
            mediaDominantHex, elapsedSeconds, deltaSeconds);

        leds.Fill(solid);
    }

    private static Rgb24 ComputeBreathing(Rgb24 baseColor, int speed, double elapsedSeconds)
    {
        double freqHz = 0.15 + (Math.Clamp(speed, 1, 100) / 100.0) * 0.85;
        double wave = 0.5 - 0.5 * Math.Cos(elapsedSeconds * freqHz * Math.PI * 2.0);
        int pct = (int)Math.Round(10.0 + wave * 90.0);
        return baseColor.WithBrightness(pct);
    }

    public static Rgb24 ComputeThermalColor(float tempC, float coldC, float warmC, float hotC)
    {
        // Ensure valid increasing thresholds
        if (warmC <= coldC) warmC = coldC + 15f;
        if (hotC <= warmC) hotC = warmC + 15f;

        var coldBlue = new Rgb24(0x00, 0x99, 0xFF);
        var coolGreen = new Rgb24(0x10, 0xD9, 0x7A);
        var warmAmber = new Rgb24(0xFF, 0x8C, 0x00);
        var hotRed = new Rgb24(0xFF, 0x1A, 0x1A);

        if (tempC <= coldC)
            return coldBlue;

        if (tempC >= hotC)
            return hotRed;

        if (tempC < warmC)
        {
            float t = (tempC - coldC) / (warmC - coldC);
            return t < 0.5f
                ? Rgb24.Lerp(coldBlue, coolGreen, t * 2f)
                : Rgb24.Lerp(coolGreen, warmAmber, (t - 0.5f) * 2f);
        }

        float th = (tempC - warmC) / (hotC - warmC);
        return Rgb24.Lerp(warmAmber, hotRed, th);
    }

    private Rgb24 ComputeSmoothedMusicColor(string dominantHex, double deltaSeconds)
    {
        var target = Rgb24.FromHex(dominantHex, new Rgb24(0x00, 0xD4, 0xFF));
        if (!_musicInitialized)
        {
            _smoothedMusicColor = target;
            _musicInitialized = true;
            return target;
        }

        float factor = (float)Math.Clamp(deltaSeconds * 4.5, 0.05, 1.0);
        _smoothedMusicColor = Rgb24.Lerp(_smoothedMusicColor, target, factor);
        return _smoothedMusicColor;
    }

    public static Rgb24 HsvToRgb(float hueDegrees, float saturation, float value)
    {
        float h = ((hueDegrees % 360f) + 360f) % 360f;
        float c = value * saturation;
        float x = c * (1f - Math.Abs((h / 60f) % 2f - 1f));
        float m = value - c;

        (float r, float g, float b) = h switch
        {
            < 60f => (c, x, 0f),
            < 120f => (x, c, 0f),
            < 180f => (0f, c, x),
            < 240f => (0f, x, c),
            < 300f => (x, 0f, c),
            _ => (c, 0f, x)
        };

        return new Rgb24(
            (byte)Math.Clamp((r + m) * 255f, 0, 255),
            (byte)Math.Clamp((g + m) * 255f, 0, 255),
            (byte)Math.Clamp((b + m) * 255f, 0, 255));
    }
}
