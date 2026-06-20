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
/// Multi-state sprite animation engine.
///
/// Each state can be supplied in EITHER form (auto-detected per folder):
///   • PNG sequence : {spritesDir}/{state}/0.png 1.png 2.png …   (sorted by name)
///   • Single GIF   : {spritesDir}/{state}/{state}.gif          (animated — frames extracted via GifBitmapDecoder)
///
/// If a folder contains a .gif, the GIF's frames take precedence over any PNGs.
/// Frame rate is fixed (configurable); GIF per-frame delays are not honoured yet.
/// Replace generated sprites with your own art by dropping files into the folders.
/// </summary>
public class SpriteAnimator : INotifyPropertyChanged
{
    private readonly DispatcherTimer _timer;
    private int _frameIdx;
    private string _currentState = "idle";
    private readonly Dictionary<string, List<BitmapSource>> _frames = new();

    public readonly string SpritesDir;

    public event PropertyChangedEventHandler? PropertyChanged;

    public BitmapSource? CurrentFrame { get; private set; }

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

    /// <summary>Load a state from explicit frame file paths (PNGs). Kept for backward compat.</summary>
    public void LoadState(string state, IEnumerable<string> frameFiles)
    {
        var images = new List<BitmapSource>();
        foreach (var f in frameFiles)
        {
            var full = Path.Combine(SpritesDir, f);
            if (File.Exists(full))
                images.Add(new BitmapImage(new Uri(full)));
        }
        Store(state, images);
    }

    /// <summary>
    /// Load a state from a directory. Precedence if multiple formats exist:
    ///   .gif  &gt;  .webp  &gt;  .png sequence
    /// </summary>
    public void LoadStateFromDirectory(string state, string dir)
    {
        if (!Directory.Exists(dir)) return;
        var images = new List<BitmapSource>();

        var gif = FirstFile(dir, "*.gif");
        var webp = FirstFile(dir, "*.webp");

        if (gif != null)
        {
            // Animated GIF — pull each frame via GifBitmapDecoder.
            var decoder = new GifBitmapDecoder(
                new Uri(gif),
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            foreach (var frame in decoder.Frames)
                images.Add(CloneFrozen(frame));
        }
        else if (webp != null)
        {
            // WebP (static or animated) — decode via Magick.NET with frame coalescing.
            foreach (var f in WebpFrameLoader.LoadFrames(webp))
                images.Add(f);
        }
        else
        {
            foreach (var png in Directory.GetFiles(dir, "*.png")
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var img = new BitmapImage(new Uri(png));
                images.Add(CloneFrozen(img));
            }
        }

        Store(state, images);
    }

    private static string? FirstFile(string dir, string pattern) =>
        Directory.GetFiles(dir, pattern)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

    private void Store(string state, List<BitmapSource> images)
    {
        if (images.Count == 0) return;
        _frames[state] = images;
        if (!_frames.ContainsKey("idle"))
            _frames["idle"] = new List<BitmapSource>(images);
    }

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

    /// <summary>Copy a bitmap's pixels into an independent frozen WriteableBitmap.</summary>
    private static BitmapSource CloneFrozen(BitmapSource src)
    {
        var copy = new WriteableBitmap(
            src.PixelWidth, src.PixelHeight,
            src.DpiX, src.DpiY, src.Format, src.Palette);
        src.CopyPixels(new System.Windows.Int32Rect(0, 0, src.PixelWidth, src.PixelHeight),
            copy.BackBuffer, copy.BackBufferStride * copy.PixelHeight, copy.BackBufferStride);
        copy.Lock();
        copy.AddDirtyRect(new System.Windows.Int32Rect(0, 0, copy.PixelWidth, copy.PixelHeight));
        copy.Unlock();
        copy.Freeze();
        return copy;
    }
}
