using System;
using System.IO;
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
    private PetState? _pet;
    private string _sessionId = "";

    /// <summary>Exe directory (absolute), used as root for all file paths.</summary>
    private readonly string _baseDir;

    /// <summary>Span of frames already loaded (belt-and-suspenders).</summary>
    private bool _framesLoaded;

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
        // 1. Sprite animation — absolute sprites dir, generate placeholder PNGs if missing
        var spritesDir = Path.Combine(_baseDir, "assets", "sprites");
        Directory.CreateDirectory(spritesDir);

        _animator = new SpriteAnimator(spritesDir, fps: 6);
        GeneratePlaceholderFrames();
        _animator.Start();
        _animator.PropertyChanged += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                if (_animator.CurrentFrame != null)
                    PetImage.Source = _animator.CurrentFrame;
            });
        };
        PetImage.Source = _animator.CurrentFrame;
        _framesLoaded = true;

        // 2. Pet state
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

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { ToggleChat(); e.Handled = true; }
        else DragMove();
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // handled via ClickCount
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
                Dispatcher.Invoke(() => _animator!.CurrentState = animState);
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

    // ── placeholder sprite frames ────────────────────────────

    private void GeneratePlaceholderFrames()
    {
        if (_framesLoaded) return;
        var dir = Path.Combine(_baseDir, "assets", "sprites");
        Directory.CreateDirectory(dir);

        foreach (var state in new[] { "idle", "happy", "thinking", "talking", "sleeping" })
        {
            var files = new System.Collections.Generic.List<string>();
            for (var i = 0; i < 4; i++)
            {
                var fileName = $"{state}_{i}.png";
                var path = Path.Combine(dir, fileName);
                if (!File.Exists(path))
                    CreatePlaceholderFrame(state, i, path);
                files.Add(fileName);
            }
            _animator?.LoadState(state, files);
        }
    }

    private static void CreatePlaceholderFrame(string state, int index, string path)
    {
        const int w = 80, h = 80;
        var bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[w * h * 4];

        var colors = state switch
        {
            "idle" => (r: 200, g: 200, b: 240),
            "happy" => (r: 240, g: 220, b: 120),
            "thinking" => (r: 180, g: 200, b: 240),
            "talking" => (r: 220, g: 240, b: 200),
            "sleeping" => (r: 160, g: 160, b: 180),
            _ => (r: 200, g: 200, b: 200),
        };

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var offset = (y * w + x) * 4;
                var r = (byte)Math.Clamp(colors.r + (state == "idle" ? (int)(y * 0.3) : 0) + index * 12, 0, 255);
                var g = (byte)Math.Clamp(colors.g + (state == "happy" ? (int)(y * 0.2) : 0), 0, 255);
                var b = (byte)Math.Clamp(colors.b + index * 10, 0, 255);
                pixels[offset] = b;
                pixels[offset + 1] = g;
                pixels[offset + 2] = r;
                pixels[offset + 3] = 255;
            }
        }

        bmp.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
        using var fs = new FileStream(path, FileMode.Create);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(fs);
    }
}
