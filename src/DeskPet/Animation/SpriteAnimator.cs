using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DeskPet.Animation;

/// <summary>
/// Sprite-frame animation engine. Loads PNG frames per state and cycles
/// through them on a timer, updating CurrentFrame (which the pet window binds
/// to an Image control). State transition triggers the matching frame sequence.
/// </summary>
public class SpriteAnimator : INotifyPropertyChanged
{
    private readonly DispatcherTimer _timer;
    private int _frameIdx;
    private string _currentState = "idle";
    private readonly Dictionary<string, List<BitmapImage>> _stateFrames = new();
    private readonly string _spritesDir;

    public event PropertyChangedEventHandler? PropertyChanged;

    public BitmapImage? CurrentFrame { get; private set; }

    public string CurrentState
    {
        get => _currentState;
        set
        {
            if (_currentState != value)
            {
                _currentState = value;
                _frameIdx = 0;
                SetFrame(value);
            }
        }
    }

    public SpriteAnimator(string spritesDir, int fps = 8)
    {
        _spritesDir = spritesDir;
        _timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(1000.0 / fps),
            DispatcherPriority.Normal,
            OnTick,
            Dispatcher.CurrentDispatcher);
    }

    public void LoadState(string state, List<string> frameFiles)
    {
        var images = new List<BitmapImage>();
        foreach (var f in frameFiles)
        {
            var fullPath = Path.Combine(_spritesDir, f);
            if (File.Exists(fullPath))
                images.Add(new BitmapImage(new Uri(fullPath)));
            else
                System.Diagnostics.Debug.WriteLine($"SpriteAnimator: missing frame {fullPath}");
        }
        if (images.Count == 0)
        {
            // Never leave a state with zero frames — copy idle as fallback.
            if (_stateFrames.TryGetValue("idle", out var idleFrames) && idleFrames.Count > 0)
                images = new List<BitmapImage>(idleFrames);
            else return; // nothing to load, skip
        }
        _stateFrames[state] = images;
        if (!_stateFrames.ContainsKey("idle"))
            _stateFrames["idle"] = new List<BitmapImage>(images);
    }

    public void Start()
    {
        if (!_stateFrames.TryGetValue(_currentState, out var frames) || frames.Count == 0)
            return;
        _frameIdx = 0;
        CurrentFrame = frames[0];
        Notify(nameof(CurrentFrame));
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_stateFrames.TryGetValue(_currentState, out var frames) || frames.Count == 0)
            return;
        _frameIdx = (_frameIdx + 1) % frames.Count;
        CurrentFrame = frames[_frameIdx];
        Notify(nameof(CurrentFrame));
    }

    private void SetFrame(string state)
    {
        if (_stateFrames.TryGetValue(state, out var frames) && frames.Count > 0)
        {
            CurrentFrame = frames[0];
            Notify(nameof(CurrentFrame));
        }
    }

    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
