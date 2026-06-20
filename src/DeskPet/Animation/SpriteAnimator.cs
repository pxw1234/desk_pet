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
/// Multi-state sprite-frame animation engine.
///
/// Sprites live under {spritesDir}/ as PNG sequences:
///   {spritesDir}/idle/0.png  1.png  2.png  ...     (folder of frames)
///   or {spritesDir}/idle.png                       (sprite sheet: M×N grid)
///
/// States are mapped to MoodEngine emotions and interaction triggers.
/// </summary>
public class SpriteAnimator : INotifyPropertyChanged
{
    private readonly DispatcherTimer _timer;
    private int _frameIdx;
    private string _currentState = "idle";
    private readonly Dictionary<string, List<BitmapImage>> _frames = new();

    /// <summary>Sprite base directory (absolute).</summary>
    public readonly string SpritesDir;

    /// <summary>Transition state name used for smooth blends (optional).</summary>
    public string? TransitionState { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public BitmapImage? CurrentFrame { get; private set; }

    public string CurrentState
    {
        get => _currentState;
        set
        {
            if (_currentState == value) return;
            _currentState = value;
            _frameIdx = 0;
            SetFrame(value);
        }
    }

    public SpriteAnimator(string spritesDir, int fps = 8)
    {
        SpritesDir = spritesDir;
        _timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(1000.0 / fps),
            DispatcherPriority.Normal, OnTick, Dispatcher.CurrentDispatcher);
    }

    /// <summary>Load frame files from a folder (per state). Frames sorted by name.</summary>
    public void LoadState(string state, IEnumerable<string> frameFiles)
    {
        var images = new List<BitmapImage>();
        foreach (var f in frameFiles)
        {
            var full = Path.Combine(SpritesDir, f);
            if (File.Exists(full))
                images.Add(new BitmapImage(new Uri(full)));
        }
        if (images.Count == 0) return;
        _frames[state] = images;
        if (!_frames.ContainsKey("idle") && _frames.Any())
            _frames["idle"] = new List<BitmapImage>(images);
    }

    /// <summary>Load a single PNG as a static frame for a state.</summary>
    public void LoadStaticState(string state, string filePath)
    {
        LoadState(state, new[] { filePath });
    }

    /// <summary>Check if a state has frames loaded.</summary>
    public bool HasState(string state) => _frames.ContainsKey(state) && _frames[state].Count > 0;

    public void Start()
    {
        if (_frames.TryGetValue(_currentState, out var f) && f.Count > 0)
        {
            _frameIdx = 0;
            CurrentFrame = f[0];
            Notify(nameof(CurrentFrame));
        }
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private void OnTick(object? _, EventArgs __)
    {
        if (!_frames.TryGetValue(_currentState, out var f) || f.Count == 0) return;
        _frameIdx = (_frameIdx + 1) % f.Count;
        CurrentFrame = f[_frameIdx];
        Notify(nameof(CurrentFrame));
    }

    private void SetFrame(string state)
    {
        if (_frames.TryGetValue(state, out var f) && f.Count > 0)
        {
            CurrentFrame = f[0];
            Notify(nameof(CurrentFrame));
        }
    }

    private void Notify([CallerMemberName] string? n = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
