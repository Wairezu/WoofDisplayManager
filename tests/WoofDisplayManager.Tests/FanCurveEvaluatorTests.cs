using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class FanCurveEvaluatorTests
{
    [Fact]
    public void InterpolateSpeed_ComputesExactEndpointsMidpointsAndClamping()
    {
        var points = new List<FanCurvePoint>
        {
            new(30f, 25f),
            new(50f, 50f),
            new(70f, 80f),
            new(85f, 100f)
        };

        // Clamped below min & above max
        Assert.Equal(25f, FanCurveEvaluator.InterpolateSpeed(points, 15f), 2);
        Assert.Equal(100f, FanCurveEvaluator.InterpolateSpeed(points, 95f), 2);

        // Exact points
        Assert.Equal(25f, FanCurveEvaluator.InterpolateSpeed(points, 30f), 2);
        Assert.Equal(50f, FanCurveEvaluator.InterpolateSpeed(points, 50f), 2);

        // Linear midpoints
        Assert.Equal(37.5f, FanCurveEvaluator.InterpolateSpeed(points, 40f), 2);
        Assert.Equal(65f, FanCurveEvaluator.InterpolateSpeed(points, 60f), 2);
    }

    [Fact]
    public void InterpolateSpeed_HandlesUnsortedPointsSafely()
    {
        var unsorted = new List<FanCurvePoint>
        {
            new(80f, 100f),
            new(30f, 20f),
            new(55f, 60f)
        };

        Assert.Equal(40f, FanCurveEvaluator.InterpolateSpeed(unsorted, 42.5f), 2);
    }

    [Fact]
    public void EvaluateNext_AppliesAsymmetricHysteresis()
    {
        var curve = new FanCurveConfig
        {
            HysteresisC = 3f,
            SmoothingFactor = 1.0f, // Instant smoothing to isolate hysteresis
            Points = [new(30f, 30f), new(80f, 80f)]
        };

        var evaluator = new FanCurveEvaluator();

        // Heat up to 60°C -> immediate 60%
        Assert.Equal(60f, evaluator.EvaluateNext(curve, 60f, 85f, out bool em1), 2);
        Assert.False(em1);

        // Small cool down by 2°C (< 3°C hysteresis) -> holds 60%
        Assert.Equal(60f, evaluator.EvaluateNext(curve, 58f, 85f, out _), 2);

        // Cool down by 3.5°C (>= 3°C hysteresis) -> drops to 56.5%
        Assert.Equal(56.5f, evaluator.EvaluateNext(curve, 56.5f, 85f, out _), 2);

        // Heat spike back to 65°C -> responds immediately
        Assert.Equal(65f, evaluator.EvaluateNext(curve, 65f, 85f, out _), 2);
    }

    [Fact]
    public void EvaluateNext_AppliesExponentialSmoothing()
    {
        var curve = new FanCurveConfig
        {
            HysteresisC = 0f,
            SmoothingFactor = 0.5f,
            Points = [new(30f, 30f), new(80f, 80f)]
        };

        var evaluator = new FanCurveEvaluator();
        Assert.Equal(40f, evaluator.EvaluateNext(curve, 40f, 85f, out _), 2);
        // Step toward 80%: 40 + 0.5 * (80 - 40) = 60
        Assert.Equal(60f, evaluator.EvaluateNext(curve, 80f, 85f, out _), 2);
        // Next step: 60 + 0.5 * (80 - 60) = 70
        Assert.Equal(70f, evaluator.EvaluateNext(curve, 80f, 85f, out _), 2);
    }

    [Fact]
    public void EvaluateNext_EmergencyTemperatureForces100PercentImmediately()
    {
        var curve = new FanCurveConfig
        {
            HysteresisC = 5f,
            SmoothingFactor = 0.1f,
            Points = [new(30f, 20f), new(80f, 60f)]
        };

        var evaluator = new FanCurveEvaluator();
        _ = evaluator.EvaluateNext(curve, 40f, 85f, out bool emBefore);
        Assert.False(emBefore);

        // Hit 85°C emergency threshold -> must immediately jump to 100% bypassing smoothing
        float pwm = evaluator.EvaluateNext(curve, 85f, 85f, out bool emHit);
        Assert.True(emHit);
        Assert.Equal(100f, pwm, 2);
    }

    [Theory]
    [InlineData(FanGlobalPreset.Silent, 50f, 30f, 80f, 65f)]
    [InlineData(FanGlobalPreset.Balanced, 30f, 40f, 82f, 85f)]
    [InlineData(FanGlobalPreset.Performance, 30f, 55f, 78f, 100f)]
    [InlineData(FanGlobalPreset.FullSpeed, 30f, 100f, 80f, 100f)]
    public void FanPresets_ApplyGlobalPreset_UpdatesAllChannelsSimultaneously(
        FanGlobalPreset preset, float t1, float expectedPwm1, float t2, float expectedPwm2)
    {
        var cfg = new FanConfig();
        var channels = new (string Id, string Name)[]
        {
            ("/lpc/nct6798d/control/0", "Fan #1"),
            ("/lpc/nct6798d/control/1", "Fan #2"),
            ("/lpc/nct6798d/control/2", "Fan #3")
        };

        FanPresets.ApplyGlobalPreset(cfg, channels, preset);

        Assert.True(cfg.Enabled);
        Assert.Equal(3, cfg.Curves.Count);
        foreach (var curve in cfg.Curves)
        {
            Assert.True(curve.Enabled);
            Assert.Equal(expectedPwm1, FanCurveEvaluator.InterpolateSpeed(curve.Points, t1), 1);
            Assert.Equal(expectedPwm2, FanCurveEvaluator.InterpolateSpeed(curve.Points, t2), 1);
        }
    }

    [Fact]
    public void FanPresets_ApplyGlobalPreset_BiosAutoDisablesAllChannels()
    {
        var cfg = new FanConfig();
        var channels = new (string Id, string Name)[]
        {
            ("/lpc/nct6798d/control/0", "Fan #1"),
            ("/lpc/nct6798d/control/1", "Fan #2")
        };

        FanPresets.ApplyGlobalPreset(cfg, channels, FanGlobalPreset.Performance);
        Assert.True(cfg.Enabled);
        Assert.All(cfg.Curves, c => Assert.True(c.Enabled));

        FanPresets.ApplyGlobalPreset(cfg, channels, FanGlobalPreset.BiosAuto);
        Assert.False(cfg.Enabled);
        Assert.All(cfg.Curves, c => Assert.False(c.Enabled));
    }

    [Fact]
    public void FanPresets_CustomNames_PersistAndReloadViaConfigJsonAndCanReset()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"woof_fan_names_{Guid.NewGuid():N}", "config.json");
        try
        {
            var svc1 = new WoofDisplayManager.Core.Services.ConfigService(tempPath);
            svc1.Update(c =>
            {
                FanPresets.SetCustomName(c.Fans, "/lpc/nct6798d/control/0", "Radiatore AIO");
                FanPresets.SetCustomName(c.Fans, "/lpc/nct6798d/control/1", "Posteriore");
            });

            // Reload from disk in a brand-new ConfigService instance
            var svc2 = new WoofDisplayManager.Core.Services.ConfigService(tempPath);
            Assert.Equal("Radiatore AIO", FanPresets.ResolveDisplayName(svc2.Current.Fans, "/lpc/nct6798d/control/0", "Fan #1"));
            Assert.Equal("Posteriore", FanPresets.ResolveDisplayName(svc2.Current.Fans, "/LPC/NCT6798D/CONTROL/1", "Fan #2"));
            Assert.Equal("Fan #3", FanPresets.ResolveDisplayName(svc2.Current.Fans, "/lpc/nct6798d/control/2", "Fan #3"));
            Assert.True(FanPresets.HasCustomName(svc2.Current.Fans, "/lpc/nct6798d/control/0"));

            // Reset Fan #1 back to original hardware name
            svc2.Update(c => FanPresets.SetCustomName(c.Fans, "/lpc/nct6798d/control/0", null));
            var svc3 = new WoofDisplayManager.Core.Services.ConfigService(tempPath);
            Assert.Equal("Fan #1", FanPresets.ResolveDisplayName(svc3.Current.Fans, "/lpc/nct6798d/control/0", "Fan #1"));
            Assert.False(FanPresets.HasCustomName(svc3.Current.Fans, "/lpc/nct6798d/control/0"));
            Assert.Equal("Posteriore", FanPresets.ResolveDisplayName(svc3.Current.Fans, "/lpc/nct6798d/control/1", "Fan #2"));
        }
        finally
        {
            var dir = Path.GetDirectoryName(tempPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AutoSmartFanState_TransitionsSmoothlyBetweenIdleSilentAndGamingPerformanceWithDebounce()
    {
        var state = new AutoSmartFanState();
        var t0 = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        // 1. Idle: stays on Silent safety curve (~34% at 50°C, 60% at 65°C, 85% at 75°C, 100% at 85°C)
        state.Update(isGameActive: false, t0, out bool inGame0);
        Assert.False(inGame0);
        Assert.InRange(state.EvaluateTargetPwm(50f, 85f, out bool em0), 30f, 36f);
        Assert.False(em0);
        Assert.Equal(60f, state.EvaluateTargetPwm(65f, 85f, out _), 1);
        Assert.Equal(85f, state.EvaluateTargetPwm(75f, 85f, out _), 1);
        Assert.Equal(100f, state.EvaluateTargetPwm(85f, 85f, out bool emHit), 1);
        Assert.True(emHit);

        // 2. Game starts: transitions smoothly over 4s toward Performance (~70% at 50°C)
        state.Update(isGameActive: true, t0.AddSeconds(2), out bool inGameMid);
        Assert.True(inGameMid);
        float midPwm = state.EvaluateTargetPwm(50f, 85f, out _);
        Assert.InRange(midPwm, 45f, 65f); // Smoothly halfway between Silent (~34%) and Performance (70%)

        state.Update(isGameActive: true, t0.AddSeconds(5), out bool inGameFull);
        Assert.True(inGameFull);
        Assert.Equal(70f, state.EvaluateTargetPwm(50f, 85f, out _), 1);

        // 3. Game exits: holds Performance during 10s debounce (at +6s still Gaming)
        state.Update(isGameActive: false, t0.AddSeconds(11), out bool stillDebouncing);
        Assert.True(stillDebouncing);
        Assert.Equal(70f, state.EvaluateTargetPwm(50f, 85f, out _), 1);

        // 4. After 10s debounce passes (+11s after game last active) + 4s ramp down -> back to Silent (~34%)
        state.Update(isGameActive: false, t0.AddSeconds(16), out bool backToIdle1);
        Assert.False(backToIdle1);
        state.Update(isGameActive: false, t0.AddSeconds(21), out bool backToIdle2);
        Assert.False(backToIdle2);
        Assert.InRange(state.EvaluateTargetPwm(50f, 85f, out _), 30f, 36f);
    }

    [Fact]
    public void FanPresets_ApplyGlobalPreset_AutoSmartPersistsAutoSmartFlag()
    {
        var cfg = new FanConfig();
        var channels = new (string Id, string Name)[]
        {
            ("/lpc/nct6798d/control/0", "Fan #1"),
            ("/lpc/nct6798d/control/1", "Fan #2")
        };

        FanPresets.ApplyGlobalPreset(cfg, channels, FanGlobalPreset.AutoSmart);
        Assert.True(cfg.Enabled);
        Assert.True(cfg.AutoSmartEnabled);
        Assert.Equal("AutoSmart", cfg.ActiveGlobalPreset);
        Assert.Equal(2, cfg.Curves.Count);
        Assert.All(cfg.Curves, c => Assert.True(c.Enabled));
    }
}
