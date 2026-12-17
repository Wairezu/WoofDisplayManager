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
}
