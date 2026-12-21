namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Thread-safe concurrency guard and manual cooldown gate (default 10s) for GitHub update checks.
/// Shared between Settings ("Check now") and sidebar footer shortcut so simultaneous checks cannot run,
/// and buttons stay disabled for at least 10 seconds from start (or until completion if a request takes longer).
/// </summary>
public sealed class UpdateCheckCooldownGate
{
    private readonly object _sync = new();
    private readonly TimeSpan _cooldown;
    private bool _isRunning;
    private DateTime _cooldownUntilUtc = DateTime.MinValue;

    public UpdateCheckCooldownGate(TimeSpan? cooldown = null)
    {
        _cooldown = cooldown ?? TimeSpan.FromSeconds(10);
    }

    public TimeSpan CooldownDuration => _cooldown;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
                return _isRunning;
        }
    }

    /// <summary>
    /// Attempts to start a manual update check. Fails if another check is already running
    /// or the 10-second cooldown from the previous manual check has not elapsed yet.
    /// </summary>
    public bool TryBeginManualCheck(DateTime utcNow, out int remainingCooldownSeconds)
    {
        lock (_sync)
        {
            if (_isRunning)
            {
                remainingCooldownSeconds = Math.Max(1, ComputeRemainingLocked(utcNow));
                return false;
            }

            int remaining = ComputeRemainingLocked(utcNow);
            if (remaining > 0)
            {
                remainingCooldownSeconds = remaining;
                return false;
            }

            _isRunning = true;
            _cooldownUntilUtc = utcNow + _cooldown;
            remainingCooldownSeconds = 0;
            return true;
        }
    }

    /// <summary>
    /// Attempts to start an automatic startup check without triggering or being blocked by manual cooldown.
    /// Still prevents overlapping concurrent checks.
    /// </summary>
    public bool TryBeginAutomaticCheck()
    {
        lock (_sync)
        {
            if (_isRunning)
                return false;

            _isRunning = true;
            return true;
        }
    }

    /// <summary>
    /// Marks the currently running check as completed (must always be invoked in a finally block).
    /// </summary>
    public void CompleteCheck()
    {
        lock (_sync)
        {
            _isRunning = false;
        }
    }

    public int GetRemainingCooldownSeconds(DateTime utcNow)
    {
        lock (_sync)
        {
            return ComputeRemainingLocked(utcNow);
        }
    }

    public bool CanStartManualCheck(DateTime utcNow)
    {
        lock (_sync)
        {
            return !_isRunning && ComputeRemainingLocked(utcNow) == 0;
        }
    }

    private int ComputeRemainingLocked(DateTime utcNow)
    {
        if (utcNow >= _cooldownUntilUtc)
            return 0;

        double seconds = (_cooldownUntilUtc - utcNow).TotalSeconds;
        return seconds <= 0 ? 0 : (int)Math.Ceiling(seconds);
    }
}
