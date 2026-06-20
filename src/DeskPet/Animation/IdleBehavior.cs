using System;
using System.Windows.Threading;

namespace DeskPet.Animation;

/// <summary>
/// Autonomous idle behaviors for the desk pet. Triggers random animations
/// (blink, look around, sit, walk, occasional emotion) on a timer so the
/// pet feels "alive" even without user interaction.
///
/// Hook: call Start() after the animator is loaded, and subscribe to
/// OnStateChange to update the SpriteAnimator.CurrentState.
/// </summary>
public class IdleBehavior
{
    private readonly DispatcherTimer _timer;
    private readonly Random _rng = new();
    private string _lastNonTransientState = "idle";
    private readonly SpriteAnimator _animator;

    /// <summary>Fires when a new idle animation state should be shown.</summary>
    public event Action<string>? OnStateChange;

    /// <summary>Fires when the pet should move (dx, dy pixels on canvas).</summary>
    public event Action<int, int>? OnMove;

    private static readonly string[] TransientStates = { "blink", "surprised" };
    private static readonly string[] PersistentStates = { "idle", "sit", "walk", "happy", "thinking", "sleeping", "love" };
    private static readonly string[] EmoStates = { "happy", "thinking", "love" };

    public IdleBehavior(SpriteAnimator animator, double intervalSec = 4.0)
    {
        _animator = animator;
        _timer = new DispatcherTimer(
            TimeSpan.FromSeconds(intervalSec),
            DispatcherPriority.Background,
            OnTick,
            Dispatcher.CurrentDispatcher);
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    /// <summary>Poke the pet — triggers a quick reaction then returns to previous state.</summary>
    public void Poke()
    {
        // Quick surprise → return to idle after 1s
        OnStateChange?.Invoke("surprised");
        var returnState = _lastNonTransientState;
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(1.2), DispatcherPriority.Normal,
            (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                OnStateChange?.Invoke(returnState);
            }, Dispatcher.CurrentDispatcher);
        timer.Start();
    }

    private void OnTick(object? _, EventArgs __)
    {
        var roll = _rng.NextDouble();

        if (roll < 0.20)
        {
            // Blink (transient, returns after one cycle)
            TriggerTransient("blink", 0.4);
        }
        else if (roll < 0.35)
        {
            // Random emotion
            var emo = EmoStates[_rng.Next(EmoStates.Length)];
            TriggerPersistent(emo, 3.0);
        }
        else if (roll < 0.45 && _animator.HasState("walk"))
        {
            // Walk a few steps
            TriggerPersistent("walk", 2.5);
            var dx = _rng.Next(-60, 61);
            var dy = _rng.Next(-20, 21);
            OnMove?.Invoke(dx, dy);
        }
        else if (roll < 0.52 && _animator.HasState("sit"))
        {
            TriggerPersistent("sit", 4.0);
        }
        else if (roll < 0.57 && _animator.HasState("sleeping"))
        {
            TriggerPersistent("sleeping", 6.0);
        }
        // else: stay in current state (no change)
    }

    private void TriggerTransient(string state, double durationSec)
    {
        var saved = _lastNonTransientState;
        OnStateChange?.Invoke(state);
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(durationSec), DispatcherPriority.Normal,
            (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                OnStateChange?.Invoke(saved);
            }, Dispatcher.CurrentDispatcher);
        timer.Start();
    }

    private void TriggerPersistent(string state, double durationSec)
    {
        var saved = _lastNonTransientState;
        _lastNonTransientState = state;
        OnStateChange?.Invoke(state);
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(durationSec), DispatcherPriority.Normal,
            (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                _lastNonTransientState = saved;
                OnStateChange?.Invoke(saved);
            }, Dispatcher.CurrentDispatcher);
        timer.Start();
    }
}
