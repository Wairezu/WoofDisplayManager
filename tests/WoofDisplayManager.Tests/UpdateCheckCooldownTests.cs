using System.Text.Json;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class UpdateCheckCooldownTests
{
    [Fact]
    public void ManualCheck_Enforces10SecondCooldown_AndBlocksConcurrentChecks()
    {
        var gate = new UpdateCheckCooldownGate(TimeSpan.FromSeconds(10));
        var t0 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(gate.CanStartManualCheck(t0));
        Assert.True(gate.TryBeginManualCheck(t0, out int rem0));
        Assert.Equal(0, rem0);
        Assert.True(gate.IsRunning);

        // Concurrent call while running is rejected
        Assert.False(gate.TryBeginManualCheck(t0.AddSeconds(1), out int remConcurrent));
        Assert.True(remConcurrent >= 9);

        // Even after request finishes at +2s, cooldown remains active until +10s
        gate.CompleteCheck();
        Assert.False(gate.IsRunning);
        Assert.False(gate.CanStartManualCheck(t0.AddSeconds(2)));
        Assert.Equal(8, gate.GetRemainingCooldownSeconds(t0.AddSeconds(2)));
        Assert.False(gate.TryBeginManualCheck(t0.AddSeconds(9.5), out int remLate));
        Assert.Equal(1, remLate);

        // At +10s cooldown expires and manual check is allowed again
        Assert.True(gate.CanStartManualCheck(t0.AddSeconds(10)));
        Assert.True(gate.TryBeginManualCheck(t0.AddSeconds(10), out int remAfter));
        Assert.Equal(0, remAfter);
        gate.CompleteCheck();
    }

    [Fact]
    public void ManualCheck_LongRunningRequest_RemainsBlockedUntilCompletion()
    {
        var gate = new UpdateCheckCooldownGate(TimeSpan.FromSeconds(10));
        var t0 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(gate.TryBeginManualCheck(t0, out _));

        // Even after 15 seconds, if still running, another check cannot start
        Assert.False(gate.CanStartManualCheck(t0.AddSeconds(15)));
        Assert.False(gate.TryBeginManualCheck(t0.AddSeconds(15), out _));

        // Once completed (e.g. finally after network error/timeout), immediately available since >10s passed
        gate.CompleteCheck();
        Assert.True(gate.CanStartManualCheck(t0.AddSeconds(15)));
        Assert.True(gate.TryBeginManualCheck(t0.AddSeconds(15), out _));
        gate.CompleteCheck();
    }

    [Fact]
    public void AutomaticStartupCheck_DoesNotTriggerManualCooldown()
    {
        var gate = new UpdateCheckCooldownGate(TimeSpan.FromSeconds(10));
        var t0 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(gate.TryBeginAutomaticCheck());
        Assert.False(gate.TryBeginManualCheck(t0, out _)); // blocked only while running
        gate.CompleteCheck();

        // Immediately after automatic check completes, manual check is allowed without 10s penalty
        Assert.True(gate.CanStartManualCheck(t0.AddSeconds(1)));
        Assert.True(gate.TryBeginManualCheck(t0.AddSeconds(1), out _));
        gate.CompleteCheck();
    }

    [Fact]
    public void LegacyJsonWithCybersecurityTheme_FallsBackToClean()
    {
        const string jsonStringTheme = """{"Display":{"ThemeStyle":"Cybersecurity"}}""";
        var cfg1 = JsonSerializer.Deserialize<AppConfig>(jsonStringTheme);
        Assert.NotNull(cfg1);
        Assert.Equal(LcdThemeStyle.CleanModern, cfg1!.Display.ThemeStyle);

        const string jsonNumericTheme = """{"Display":{"ThemeStyle":12}}""";
        var cfg2 = JsonSerializer.Deserialize<AppConfig>(jsonNumericTheme);
        Assert.NotNull(cfg2);
        Assert.Equal(LcdThemeStyle.CleanModern, cfg2!.Display.ThemeStyle);
    }
}
