using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskPet.Services;

/// <summary>
/// VPet-inspired desktop physics & edge effects:
///
///  • Free fall: when thrown (drag-release with velocity), the pet accelerates
///    downward under gravity, bounces on the floor (taskbar) with restitution,
///    and lands.  Maps to VPet's MoveTimer + MoveTimerPoint gravity drop.
///
///  • Edge cling (SideHide): when grounded at the left/right screen edge, the
///    pet shifts half off-screen and clings. When the mouse approaches, it peeks
///    back out (VPet's SideHide_Left/Right_Rise peek). A click pulls it back.
///
/// State names emitted map to existing SpriteAnimator states:
///   "surprised" (falling), "blink" (land pop), "idle" (grounded/hidden), "happy" (peek).
/// </summary>
public sealed class PetPhysics : IDisposable
{
    private readonly Window _win;
    private readonly Action<string> _setState;
    private readonly DispatcherTimer _timer;
    private DateTime _lastTick;

    private double _vx, _vy;     // velocity in px/s (DIPs)
    private bool _airborne;
    private Edge _edge = Edge.None;
    private bool _wasPeeking;

    private enum Edge { None, Left, Right }

    // Tunable constants
    private const double Gravity = 2200;        // px/s^2
    private const double Restitution = 0.4;     // bounce energy retained on floor
    private const double AirDragPerSec = 0.55;  // horizontal drag while airborne
    private const double StopBounceV = 90;      // below |vy| → settle on floor
    private const double EdgeEnterPx = 28;      // grounded within this of edge → cling
    private const double ClingOff = 0.5;        // fraction of width pushed off-screen
    private const double PeekRange = 110;       // mouse proximity (px) to peek

    public bool Enabled { get; set; } = true;
    public bool IsAirborne => _airborne;
    public bool IsClinging => _edge != Edge.None;

    private bool _paused;

    /// <summary>Pause physics stepping (e.g. while the user is dragging).</summary>
    public void Pause() => _paused = true;
    public void Resume() { _paused = false; _lastTick = DateTime.Now; }

    public PetPhysics(Window win, Action<string> setState, int fps = 60)
    {
        _win = win;
        _setState = setState;
        _timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(1000.0 / fps),
            DispatcherPriority.Render, Tick, Dispatcher.CurrentDispatcher);
    }

    public void Start()
    {
        _lastTick = DateTime.Now;
        _timer.Start();
    }

    public void Dispose() => _timer.Stop();

    /// <summary>Throw the pet with a velocity (px/s). Begins free fall.
    /// An upward flick (vy&lt;0) makes it rise, then fall and bounce on the floor.</summary>
    public void Throw(Vector v)
    {
        if (!Enabled) return;
        // Amplify flicks slightly for a livelier feel, then cap absurd speeds.
        var boosted = new Vector(v.X * 1.25, v.Y * 1.25);
        const double maxSpeed = 4000;
        if (boosted.Length > maxSpeed)
            boosted = Vector.Multiply(maxSpeed / boosted.Length, boosted);
        _vx = boosted.X; _vy = boosted.Y;
        _airborne = true; _edge = Edge.None;
        _setState("surprised");
    }

    /// <summary>If clinging to an edge, pull the pet fully back on-screen. Returns true if it was clinging.</summary>
    public bool TryPullFromEdge()
    {
        if (_edge == Edge.None) return false;
        var wa = SystemParameters.WorkArea;
        _win.Left = _edge == Edge.Left ? wa.Left + 4 : wa.Right - _win.Width - 4;
        _edge = Edge.None;
        _wasPeeking = false;
        _setState("idle");
        return true;
    }

    private void Tick(object? _, EventArgs __)
    {
        var now = DateTime.Now;
        var dt = Math.Min((now - _lastTick).TotalSeconds, 0.05);
        _lastTick = now;
        if (!Enabled || _paused) return;

        var wa = SystemParameters.WorkArea;
        if (_airborne) AirborneStep(dt, wa);
        else GroundedStep(wa);
    }

    private void AirborneStep(double dt, Rect wa)
    {
        _vy += Gravity * dt;
        _vx *= Math.Pow(AirDragPerSec, dt);
        _win.Left += _vx * dt;
        _win.Top += _vy * dt;

        // Floor (taskbar)
        if (_win.Top + _win.Height >= wa.Bottom)
        {
            _win.Top = wa.Bottom - _win.Height;
            if (Math.Abs(_vy) > StopBounceV)
            {
                _vy = -_vy * Restitution;
                _setState("blink");
            }
            else
            {
                _vy = 0; _airborne = false;
                _setState("idle");
            }
        }

        // Side walls — gentle bounce
        if (_win.Left < wa.Left) { _win.Left = wa.Left; _vx = Math.Abs(_vx) * 0.3; }
        if (_win.Left + _win.Width > wa.Right) { _win.Left = wa.Right - _win.Width; _vx = -Math.Abs(_vx) * 0.3; }
        // Ceiling
        if (_win.Top < wa.Top) { _win.Top = wa.Top; if (_vy < 0) _vy = 0; }
    }

    private void GroundedStep(Rect wa)
    {
        if (_edge == Edge.None)
        {
            // Detect entering an edge while grounded (e.g. walked or dragged into it).
            if (_win.Left <= wa.Left + EdgeEnterPx)
            {
                _edge = Edge.Left;
                _win.Left = wa.Left - _win.Width * ClingOff;
                _setState("idle");
            }
            else if (_win.Left + _win.Width >= wa.Right - EdgeEnterPx)
            {
                _edge = Edge.Right;
                _win.Left = wa.Right - _win.Width * (1 - ClingOff);
                _setState("idle");
            }
        }
        else
        {
            // Peek out when the mouse approaches the clinging pet.
            var mp = GetGlobalMouseDip();
            var nearEdge = _edge == Edge.Left ? mp.X : (mp.X - _win.Left);
            var petVisibleEdge = _edge == Edge.Left
                ? _win.Left + _win.Width
                : _win.Left;
            var dist = Math.Abs(mp.X - petVisibleEdge);
            var peek = dist < PeekRange && mp.Y >= _win.Top - 20 && mp.Y <= _win.Top + _win.Height + 20;
            if (peek != _wasPeeking)
            {
                _wasPeeking = peek;
                _setState(peek ? "happy" : "idle");
            }
            _ = nearEdge;
        }
    }

    // ── global cursor position → DIPs ─────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    private static Point GetGlobalMouseDip()
    {
        GetCursorPos(out var pt);
        var scale = 1.0;
        var src = PresentationSource.FromVisual(Application.Current?.MainWindow ?? null!);
        if (src != null) scale = src.CompositionTarget.TransformToDevice.M11;
        if (scale <= 0) scale = 1;
        return new Point(pt.X / scale, pt.Y / scale);
    }
}
