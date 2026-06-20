using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskPet.Animation;
using DeskPet.Models;
using DeskPet.Services;
using Serilog;

namespace DeskPet;

public partial class MainWindow : Window
{
    private ProcessManager? _pm;
    private AiServiceClient? _ai;
    private SpriteAnimator? _animator;
    private IdleBehavior? _idle;
    private PetPhysics? _physics;
    private PetState? _pet;
    private string _sessionId = "";

    // Manual drag state (replaces DragMove so we can measure release velocity)
    private bool _dragging;
    private Point _dragStartScreen, _dragStartWin, _dragLastScreen;
    private DateTime _dragLastTime;
    private Vector _dragVelocity;

    private readonly string _baseDir;

    public MainWindow()
    {
        InitializeComponent();

        _baseDir = AppDomain.CurrentDomain.BaseDirectory;

        // ── crash-proof: redirect unhandled exceptions to Serilog before we die ──
        SetupSerilog();
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled exception, app will terminate");
        };

        Loaded += async (_, _) =>
        {
            try { await OnLoadedAsync(); }
            catch (Exception ex)
            {
                Log.Fatal(ex, "OnLoadedAsync crashed");
                StatusBar.Text = $"启动失败: {ex.Message}";
            }
        };
        Closing += (_, _) => _pm?.Dispose();
    }

    // ── init helpers ─────────────────────────────────────────

    private void SetupSerilog()
    {
        var logDir = Path.Combine(_baseDir, "logs");
        Directory.CreateDirectory(logDir);
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(Path.Combine(logDir, "deskpet.log"), rollingInterval: RollingInterval.Day)
            .MinimumLevel.Debug()
            .CreateLogger();
        Log.Information("DeskPet starting, baseDir={BaseDir}", _baseDir);
    }

    private async Task OnLoadedAsync()
    {
        // 1. Sprites — procedural cat expressions (10 states × 2–4 frames)
        //    Set CatSpriteGenerator.UseGeneratedSprites = false to use ONLY your own
        //    PNG sequences / GIF files dropped into assets/sprites/{state}/.
        var spritesDir = Path.Combine(_baseDir, "assets", "sprites");
        _animator = new SpriteAnimator(spritesDir, fps: 6);
        if (CatSpriteGenerator.UseGeneratedSprites)
            CatSpriteGenerator.GenerateAll(spritesDir);

        // Load every state from its subfolder (PNG sequence OR a single .gif).
        foreach (var state in new[] { "idle","happy","thinking","talking","sleeping","surprised","love","sit","walk","blink" })
        {
            _animator.LoadStateFromDirectory(state, Path.Combine(spritesDir, state));
        }

        _animator.Start();
        _animator.PropertyChanged += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            { if (_animator.CurrentFrame != null) PetImage.Source = _animator.CurrentFrame; });
        };
        PetImage.Source = _animator.CurrentFrame;
        // 2. Idle behaviors — autonomous blinking, walking, sitting, emotions
        _idle = new IdleBehavior(_animator, intervalSec: 4.0);
        _idle.OnStateChange += state =>
        {
            Dispatcher.Invoke(() =>
            {
                if (_animator.HasState(state))
                    _animator.CurrentState = state;
            });
        };
        _idle.OnMove += (dx, dy) =>
        {
            Dispatcher.Invoke(() =>
            {
                // Only walk when grounded & not clinging (physics owns airborne/edge)
                if (_physics is { IsAirborne: true } || _physics is { IsClinging: true }) return;
                var wa = SystemParameters.WorkArea;
                Left = Math.Max(4, Math.Min(wa.Width - Width - 4, Left + dx));
                Top = wa.Bottom - Height; // stay on the floor (taskbar)
            });
        };
        _idle.Start();

        // 2b. Physics — free fall + edge cling (VPet-style)
        // Start the pet sitting on the floor, centered.
        {
            var wa0 = SystemParameters.WorkArea;
            Top = wa0.Bottom - Height;
            Left = (wa0.Width - Width) / 2;
        }
        _physics = new PetPhysics(this, state =>
        {
            Dispatcher.Invoke(() =>
            {
                if (_animator.HasState(state))
                    _animator.CurrentState = state;
            });
        });
        _physics.Start();

        // 3. Pet state
        _pet = new PetState();
        _pet.StartDecay();

        // 3. Locate the Node microservice
        //    exeDir = .../DeskPet/bin/Debug/net6.0-windows
        //    Up 5 levels → repo root, then down into src/ai-microservice
        var aiDir = Path.GetFullPath(Path.Combine(_baseDir,
            "..", "..", "..", "..", "..", "src", "ai-microservice"));
        Log.Information("ai-microservice dir resolved to {Dir} (exists={Exists})",
            aiDir, Directory.Exists(aiDir));

        if (!Directory.Exists(aiDir))
        {
            StatusBar.Text = "未找到 AI 微服务目录，请在项目根目录下运行";
            return;
        }

        // 4. Process manager (AI subprocess)
        _pm = new ProcessManager(aiDir);
        _pm.OnStatusMessage += msg => Dispatcher.Invoke(() => StatusBar.Text = msg);
        _pm.OnReady += ready =>
        {
            Dispatcher.Invoke(() =>
                StatusBar.Text = ready ? "AI 就绪" : "AI 离线（预设模式）");
        };
        _pm.OnPortReady += port =>
        {
            _ai = new AiServiceClient(port);
            _ = CreateDefaultSessionAsync();
        };

        // 5. API key
        // Right-click context menu (settings + restart AI)
        var ctx = new ContextMenu();
        var settingsItem = new MenuItem { Header = "⚙ 设置" };
        settingsItem.Click += (_, _) => ShowSettings();
        ctx.Items.Add(settingsItem);
        var restartItem = new MenuItem { Header = "🔄 重启 AI" };
        restartItem.Click += async (_, _) => await RestartAiAsync();
        ctx.Items.Add(restartItem);
        ContextMenu = ctx;

        var apiKey = SecretStore.LoadApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var dlg = new SettingsWindow { Owner = this };
            if (dlg.ShowDialog() == true)
                apiKey = SecretStore.LoadApiKey();
        }

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            var baseUrl = SecretStore.LoadBaseUrl();
            var model = SecretStore.LoadModel();
            StatusBar.Text = "正在启动 AI 服务…";
            await _pm.StartAsync(apiKey, model, baseUrl);
        }
        else
        {
            StatusBar.Text = "右键 → 设置，填入 API Key";
        }
    }

    private async Task CreateDefaultSessionAsync()
    {
        if (_ai == null) return;
        try
        {
            var prompt = SecretStore.LoadSystemPrompt();
            _sessionId = await _ai.CreateSessionAsync(prompt);
            Log.Information("Default session created: {Session}", _sessionId);
        }
        catch (Exception ex) { Log.Warning(ex, "CreateDefaultSession failed"); }
    }

    // ── window controls ───────────────────────────────────────

    // ── Drag / throw / click (on the pet body) ────────────────

    /// <summary>Convert a screen-space point (physical px) → DIPs (matches Left/Top).</summary>
    private Point ToDip(Point screenPx)
    {
        var src = PresentationSource.FromVisual(this);
        var m = src?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return m.Transform(screenPx);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2)
        {
            // Double-click → toggle chat; cancel any in-progress drag.
            _dragging = false;
            ReleaseMouseCapture();
            ToggleChat();
            e.Handled = true;
            return;
        }

        // Don't hijack a drag when the user clicks a text box / button (chat input).
        if (e.OriginalSource is TextBox or Button or PasswordBox or ComboBox) return;

        // Begin manual drag (DIP units, so window follows the cursor 1:1 at any DPI).
        _dragging = true;
        _dragStartScreen = ToDip(PointToScreen(e.GetPosition(this)));
        _dragStartWin = new Point(Left, Top);
        _dragLastScreen = _dragStartScreen;
        _dragLastTime = DateTime.Now;
        _dragVelocity = new Vector(0, 0);
        CaptureMouse();
        _physics?.Pause();
        e.Handled = true;
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;

        var cur = ToDip(PointToScreen(e.GetPosition(this)));
        var now = DateTime.Now;
        var dt = (now - _dragLastTime).TotalSeconds;
        if (dt > 0.005)
        {
            // Favor the most recent motion (0.3/0.7) so flicks feel responsive.
            var inst = (cur - _dragLastScreen) / dt;
            _dragVelocity = Vector.Multiply(0.3, _dragVelocity) + Vector.Multiply(0.7, inst);
            _dragLastScreen = cur;
            _dragLastTime = now;
        }

        Left = _dragStartWin.X + (cur.X - _dragStartScreen.X);
        Top = _dragStartWin.Y + (cur.Y - _dragStartScreen.Y);
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        _physics?.Resume();

        var moved = (ToDip(PointToScreen(e.GetPosition(this))) - _dragStartScreen).Length;

        // If the user paused before releasing, there's no flick → drop straight down.
        var sinceLastMove = (DateTime.Now - _dragLastTime).TotalSeconds;
        var throwV = sinceLastMove < 0.12 ? _dragVelocity : new Vector(0, 0);

        if (moved < 5)
        {
            // Treat as a click: pull from edge if clinging, otherwise poke.
            if (_physics?.TryPullFromEdge() != true)
                _idle?.Poke();
        }
        else
        {
            // Placed or thrown → hand the velocity to the physics engine.
            // Upward flick (vy<0) → rises, then free-falls and bounces.
            _physics?.Throw(throwV);
        }
        e.Handled = true;
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // handled via ClickCount in Window down
    }

    private void ToggleChat()
    {
        ChatPanel.Visibility = ChatPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;
        if (ChatPanel.Visibility == Visibility.Visible)
            ChatInput.Focus();
    }

    private void ChatInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.IsKeyDown(Key.LeftShift))
        {
            e.Handled = true;
            _ = SendChatAsync(ChatInput.Text);
        }
    }

    private async void SendBtn_Click(object sender, RoutedEventArgs e)
    {
        await SendChatAsync(ChatInput.Text);
    }

    // ── chat logic ─────────────────────────────────────────────

    private async Task SendChatAsync(string text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0) return;
        if (_ai == null || _pm?.IsReady != true)
        {
            AddBubble("⚠", "AI 未就绪，请稍候或检查设置", Brushes.LightPink);
            return;
        }

        ChatInput.Text = "";
        AddBubble("🧑", text, Brushes.LightBlue);

        try
        {
            if (_sessionId.Length == 0)
                await CreateDefaultSessionAsync();

            var bubble = AddBubble("🐱", "...", Brushes.LightGreen);
            var reply = "";

            // Try streaming first (typewriter), fall back to non-streaming
            try
            {
                await _ai.ChatStreamAsync(
                    text, _sessionId, null, "default",
                    onToken: token =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            reply += token;
                            bubble.Text = reply;
                        });
                        return Task.CompletedTask;
                    },
                    onToolRequest: (_, _, _) => Task.CompletedTask,
                    onToolResult: (_, result, _) =>
                    {
                        Dispatcher.Invoke(() => reply += $"\n[工具] {result}");
                        return Task.CompletedTask;
                    },
                    onDone: (sid, _) =>
                    {
                        _sessionId = sid;
                        return Task.CompletedTask;
                    },
                    onError: (code, msg) =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            if (string.IsNullOrEmpty(reply))
                                bubble.Text = $"[{code}] {msg}";
                        });
                        return Task.CompletedTask;
                    });
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "stream failed, falling back to non-streaming");
                if (string.IsNullOrEmpty(reply))
                {
                    var (r, sid, _) = await _ai.ChatAsync(text, _sessionId);
                    Dispatcher.Invoke(() =>
                    {
                        bubble.Text = r;
                        _sessionId = sid;
                    });
                    reply = r;
                }
            }

            // ── Emotion analysis → mood → animation (phase 4) ──
            if (!string.IsNullOrEmpty(reply))
            {
                var result = MoodEngine.Analyse(reply);
                _pet?.AdjustMood(result.MoodDelta);
                var animState = MoodEngine.ToAnimationState(result.Emotion);
                if (_animator!.HasState(animState))
                    Dispatcher.Invoke(() => _animator.CurrentState = animState);
                Log.Information("MoodEngine: emo={Emo} delta={Delta} newMood={Mood} anim={Anim}",
                    result.Emotion, result.MoodDelta, _pet?.Mood, animState);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SendChatAsync failed");
            AddBubble("⚠", $"发送失败: {ex.Message}", Brushes.LightPink);
            // Fallback: canned reply when API is down
            if (ex is TaskCanceledException or TimeoutException
                || ex.Message.Contains("refused", StringComparison.OrdinalIgnoreCase))
            {
                AddBubble("🐱", ReplyFallback.RandomReply(), Brushes.LightYellow);
            }
        }
    }

    // ── Settings & restart ──────────────────────────────────

    private void ShowSettings()
    {
        var dlg = new SettingsWindow { Owner = this };
        if (dlg.ShowDialog() == true)
            _ = RestartAiAsync();
    }

    private async Task RestartAiAsync()
    {
        var wd = _pm?.WorkingDirectory;
        _pm?.Dispose();

        if (string.IsNullOrWhiteSpace(wd)) return;
        _pm = new ProcessManager(wd);

        // Re-attach event handlers
        _pm.OnStatusMessage += msg => Dispatcher.Invoke(() => StatusBar.Text = msg);
        _pm.OnReady += ready =>
            Dispatcher.Invoke(() => StatusBar.Text = ready ? "AI 就绪" : "AI 离线（预设模式）");
        _pm.OnPortReady += port =>
        {
            _ai = new AiServiceClient(port);
            _ = CreateDefaultSessionAsync();
        };

        StatusBar.Text = "正在重启 AI 服务…";
        var apiKey = SecretStore.LoadApiKey();
        if (!string.IsNullOrWhiteSpace(apiKey))
            await _pm.StartAsync(apiKey, SecretStore.LoadBaseUrl(), SecretStore.LoadModel());
    }

    private TextBlock AddBubble(string prefix, string text, Brush bg)
    {
        var tb = new TextBlock
        {
            Text = $"{prefix} {text}",
            Background = bg,
            Foreground = Brushes.Black,
            Margin = new Thickness(2),
            Padding = new Thickness(6, 3, 6, 3),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
        };
        MessageStack.Children.Add(tb);
        MessageScroller.ScrollToEnd();
        return tb;
    }

}
