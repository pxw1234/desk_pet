using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;

namespace DeskPet.Models;

/// <summary>
/// Pet breeding parameters: mood and hunger, with passive decay over time.
/// AI chat responses adjust mood via ApplyEmotion() in phase 4 (MoodEngine).
/// </summary>
public class PetState : INotifyPropertyChanged
{
    private int _mood = 80;
    private int _hunger = 70;
    private readonly DispatcherTimer _decayTimer;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Mood
    {
        get => _mood;
        private set { if (_mood != value) { _mood = Clamp(value); Notify(); } }
    }

    public int Hunger
    {
        get => _hunger;
        private set { if (_hunger != value) { _hunger = Clamp(value); Notify(); } }
    }

    public PetState()
    {
        _decayTimer = new DispatcherTimer(
            TimeSpan.FromSeconds(30), // mood decays very slowly
            DispatcherPriority.Background,
            OnDecay,
            Dispatcher.CurrentDispatcher);
    }

    public void StartDecay() => _decayTimer.Start();
    public void StopDecay() => _decayTimer.Stop();

    public void AdjustMood(int delta) => Mood += delta;
    public void Feed(int amount) => Hunger += amount;

    private void OnDecay(object? _, EventArgs __)
    {
        Mood -= 1;   // decays 1pt/30s → slow
        Hunger -= 1;
    }

    private static int Clamp(int v) => Math.Max(0, Math.Min(100, v));

    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
