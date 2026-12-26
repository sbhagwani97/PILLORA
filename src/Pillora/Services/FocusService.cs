using Microsoft.UI.Dispatching;
using Pillora.Core;

namespace Pillora.Services;

public sealed class FocusService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly DispatcherQueueTimer _timer;

    public int TotalSeconds { get; private set; }
    public int RemainingSeconds { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsCompleted { get; private set; }

    public double Progress => TotalSeconds > 0
        ? Math.Clamp(1.0 - (RemainingSeconds / (double)TotalSeconds), 0.0, 1.0)
        : 0.0;

    public string FormattedRemaining => $"{RemainingSeconds / 60:00}:{RemainingSeconds % 60:00}";

    public event Action? FocusChanged;
    public event Action? FocusCompleted;

    public FocusService(DispatcherQueue dispatcher, SettingsService settings, SoundService sound)
    {
        _settings = settings;
        _sound = sound;
        TotalSeconds = Math.Max(60, _settings.Current.DefaultFocusMinutes * 60);
        RemainingSeconds = TotalSeconds;

        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += OnTick;
    }

    public void SetPresetMinutes(int minutes)
    {
        minutes = Math.Clamp(minutes, 1, 180);
        IsRunning = false;
        IsCompleted = false;
        _timer.Stop();
        ReleaseKeepAwake();
        TotalSeconds = minutes * 60;
        RemainingSeconds = TotalSeconds;
        _sound.Play(PilloraSound.Tick);
        FocusChanged?.Invoke();
    }

    public void ToggleStartPause()
    {
        if (IsRunning)
        {
            IsRunning = false;
            _timer.Stop();
            ReleaseKeepAwake();
            _sound.Play(PilloraSound.Collapse);
        }
        else
        {
            if (RemainingSeconds <= 0)
            {
                RemainingSeconds = TotalSeconds;
                IsCompleted = false;
            }
            IsRunning = true;
            if (_settings.Current.KeepAwakeDuringFocus) AcquireKeepAwake();
            _timer.Start();
            _sound.Play(PilloraSound.FocusStart);
        }
        FocusChanged?.Invoke();
    }

    public void AddFiveMinutes()
    {
        RemainingSeconds += 300;
        TotalSeconds = Math.Max(TotalSeconds, RemainingSeconds);
        IsCompleted = false;
        _sound.Play(PilloraSound.Tick);
        FocusChanged?.Invoke();
    }

    public void Reset()
    {
        IsRunning = false;
        IsCompleted = false;
        _timer.Stop();
        ReleaseKeepAwake();
        TotalSeconds = Math.Max(60, _settings.Current.DefaultFocusMinutes * 60);
        RemainingSeconds = TotalSeconds;
        _sound.Play(PilloraSound.Tick);
        FocusChanged?.Invoke();
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        if (!IsRunning) return;
        if (RemainingSeconds > 0) RemainingSeconds--;

        if (RemainingSeconds <= 0)
        {
            IsRunning = false;
            IsCompleted = true;
            _timer.Stop();
            ReleaseKeepAwake();
            _sound.Play(PilloraSound.FocusDone);
            FocusCompleted?.Invoke();
        }
        FocusChanged?.Invoke();
    }

    private static void AcquireKeepAwake()
    {
        try
        {
            NativeMethods.SetThreadExecutionState(
                NativeMethods.EXECUTION_STATE.ES_CONTINUOUS |
                NativeMethods.EXECUTION_STATE.ES_SYSTEM_REQUIRED |
                NativeMethods.EXECUTION_STATE.ES_DISPLAY_REQUIRED);
        }
        catch { }
    }

    private static void ReleaseKeepAwake()
    {
        try
        {
            NativeMethods.SetThreadExecutionState(NativeMethods.EXECUTION_STATE.ES_CONTINUOUS);
        }
        catch { }
    }

    public void Dispose()
    {
        _timer.Stop();
        ReleaseKeepAwake();
    }
}
