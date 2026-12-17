using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Fans;

/// <summary>
/// Pure fan curve interpolation, hysteresis, smoothing, and emergency thermal fail-safe engine.
/// </summary>
public sealed class FanCurveEvaluator
{
    private float? _effectiveTempC;
    private float? _lastAppliedPwm;

    public void Reset()
    {
        _effectiveTempC = null;
        _lastAppliedPwm = null;
    }

    /// <summary>
    /// Linearly interpolates PWM speed (%) for a given temperature (°C) along the provided curve points.
    /// </summary>
    public static float InterpolateSpeed(IReadOnlyList<FanCurvePoint> points, float temperatureC)
    {
        if (points is null || points.Count == 0)
            return 50f;

        if (points.Count == 1)
            return Math.Clamp(points[0].SpeedPercent, 0f, 100f);

        // Copy and sort only if out-of-order (usually already sorted, fast O(n) check)
        IReadOnlyList<FanCurvePoint> ordered = points;
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].TemperatureC < points[i - 1].TemperatureC)
            {
                ordered = points.OrderBy(p => p.TemperatureC).ToArray();
                break;
            }
        }

        if (temperatureC <= ordered[0].TemperatureC)
            return Math.Clamp(ordered[0].SpeedPercent, 0f, 100f);

        if (temperatureC >= ordered[^1].TemperatureC)
            return Math.Clamp(ordered[^1].SpeedPercent, 0f, 100f);

        for (int i = 0; i < ordered.Count - 1; i++)
        {
            var p0 = ordered[i];
            var p1 = ordered[i + 1];

            if (temperatureC >= p0.TemperatureC && temperatureC <= p1.TemperatureC)
            {
                float span = p1.TemperatureC - p0.TemperatureC;
                if (span <= 0.0001f)
                    return Math.Clamp(p1.SpeedPercent, 0f, 100f);

                float t = (temperatureC - p0.TemperatureC) / span;
                float speed = p0.SpeedPercent + t * (p1.SpeedPercent - p0.SpeedPercent);
                return Math.Clamp(speed, 0f, 100f);
            }
        }

        return Math.Clamp(ordered[^1].SpeedPercent, 0f, 100f);
    }

    /// <summary>
    /// Computes the next PWM percentage applying emergency fail-safe, asymmetric hysteresis
    /// (fast ramp-up on heat spikes, damped ramp-down on cooling), and exponential smoothing.
    /// </summary>
    public float EvaluateNext(
        FanCurveConfig curve,
        float rawTemperatureC,
        float emergencyTempC,
        out bool isEmergency)
    {
        // Mandatory thermal fail-safe: immediately force 100% bypassing hysteresis & smoothing
        if (rawTemperatureC >= emergencyTempC)
        {
            isEmergency = true;
            _effectiveTempC = rawTemperatureC;
            _lastAppliedPwm = 100f;
            return 100f;
        }

        isEmergency = false;
        float hysteresis = Math.Clamp(curve.HysteresisC, 0f, 15f);

        if (!_effectiveTempC.HasValue)
        {
            _effectiveTempC = rawTemperatureC;
        }
        else if (rawTemperatureC > _effectiveTempC.Value)
        {
            // Heating: respond immediately
            _effectiveTempC = rawTemperatureC;
        }
        else if (_effectiveTempC.Value - rawTemperatureC >= hysteresis)
        {
            // Cooling: step down only once temperature drops by at least hysteresis °C
            _effectiveTempC = rawTemperatureC;
        }

        float targetPwm = InterpolateSpeed(curve.Points, _effectiveTempC.Value);
        float alpha = Math.Clamp(curve.SmoothingFactor, 0.05f, 1.0f);

        if (!_lastAppliedPwm.HasValue || alpha >= 0.99f)
        {
            _lastAppliedPwm = targetPwm;
        }
        else
        {
            _lastAppliedPwm = _lastAppliedPwm.Value + alpha * (targetPwm - _lastAppliedPwm.Value);
        }

        return Math.Clamp(_lastAppliedPwm.Value, 0f, 100f);
    }

    public static float SelectSourceTemperature(FanSensorSource source, HardwareSnapshot hw) => source switch
    {
        FanSensorSource.Cpu => hw.CpuTempC,
        FanSensorSource.Gpu => hw.GpuTempC,
        FanSensorSource.MaxCpuGpu => Math.Max(hw.CpuTempC, hw.GpuTempC),
        _ => hw.CpuTempC
    };
}
