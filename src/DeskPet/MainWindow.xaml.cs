using System;
using System.IO;
using System.Text.Json;
using System.Threading;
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
    private readonly string _aiWorkingDir;

    public MainWindow()
    {
        InitializeComponent();

        // Locate the Node microservice directory relative to the exe
        _aiWorkingDir = Path.GetFullPath(
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "ai-microservice"));

        SetupSerilog();

        Loaded += async (_, _) => await OnLoadedAsync();
        Closing += (_, _) => _pm?.Dispose();
    }

    private void SetupSerilog()
    {
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File("logs/deskpet.log", rollingInterval: RollingInterval.Day)
            .MinimumLevel.Debug()
            .CreateLogger();
    }

    private async Task OnLoadedAsync()
    {
        // Sprite animator — MVP: generate placeholder frames if no real sprites
        _animator = new SpriteAnimator("assets/sprites", fps: 6);
        GeneratePlaceholderFrames();
        _animator.Start();
        _animator.PropertyChanged += (_, _) =>
        {
            Dispatcher.Invoke(() => PetImage.Source = _animator.CurrentFrame);
        };
        PetImage.Source = _animator.CurrentFrame;

        // Pet state
        _pet = new PetState();
        _pet.StartDecay();

        // Process manager
        _pm = new ProcessManager(_aiWorkingDir);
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

        var apiKey = SecretStore.Load();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            // Prompt for key on first run
            var dlg = new SettingsWindow();
            if (dlg.ShowDialog() == true)
                apiKey = SecretStore.Load();
        }

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            var baseUrl = SecretStore.LoadBaseUrl();
            if (string.IsNullOrWhiteSpace(baseUrl))
                baseUrl = "https://api.deepseek.com/anthropic";
            var model = "deepseek-v4-pro";
            await _pm.StartAsync(apiKey, model, baseUrl);
        }
        else
        {
            StatusBar.Text = "请先设置 API Key（点击设置）";
        }
    }

    private async Task CreateDefaultSessionAsync()
    {
        if (_ai == null) return;
        try
        {
            _sessionId = await _ai.CreateSessionAsync(
                "你是一只住在Windows桌面的小猫桌宠，说话带喵，喜爱卖萌，偶尔高冷。");
        }
        catch { /* tolerate */ }
    }

    // ── Window events ──────────────────────────────────────────

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleChat();
            e.Handled = true;
        }
        else
        {
            DragMove(); // single-click = drag pet
        }
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // handled via ClickCount in MouseLeftButtonDown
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

    // ── Chat logic ──────────────────────────────────────────────

    private async Task SendChatAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _ai == null || _pm?.IsReady != true)
            return;

        ChatInput.Text = "";
        AddBubble("🧑", text, Brushes.LightBlue);

        try
        {
            if (_sessionId.Length == 0)
                await CreateDefaultSessionAsync();

            var bubble = AddBubble("🐱", "...", Brushes.LightGreen);
            var reply = "";

            // Use streaming for typewriter effect in MVP
            // (non-streaming is the fallback if stream fails)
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
                    onToolRequest: (callId, toolName, _) =>
                    {
                        // MVP: auto-allow read-only, reject mutating (approval UI is phase 4)
                        // Future: await SendToolApprovalAsync(callId, approved) via WS
                        return Task.CompletedTask;
                    },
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
            catch
            {
                // Fall back to non-streaming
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

            // Mood adjustment (placeholder — phase 4 MoodEngine)
            if (!string.IsNullOrEmpty(reply))
                _pet?.AdjustMood(1);
        }
        catch (Exception ex)
        {
            AddBubble("⚠", $"发送失败: {ex.Message}", Brushes.LightPink);
        }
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

    // ── Placeholder frames ───────────────────────────────────—

    private void GeneratePlaceholderFrames()
    {
        // Generate simple colored rectangles as placeholder frames for each state.
        // In production, replace with real PNG sprites under assets/sprites/.
        var dir = "assets/sprites";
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

    private void CreatePlaceholderFrame(string state, int index, string path)
    {
        // ~80x80 WPF drawing
        var w = 80; var h = 80;
        var bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[w * h * 4];
        var colors = state switch
        {
            "idle" => new byte[] { 200, 200, 240, 255 },
            "happy" => new byte[] { 240, 220, 120, 255 },
            "thinking" => new byte[] { 180, 200, 240, 255 },
            "talking" => new byte[] { 220, 240, 200, 255 },
            "sleeping" => new byte[] { 160, 160, 180, 255 },
            _ => new byte[] { 200, 200, 200, 255 },
        };
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var offset = (y * w + x) * 4;
                var r = (byte)(colors[0] + (state == "idle" ? y * 0.3 : 0) + index * 12);
                var g = (byte)(colors[1] + (state == "happy" ? y * 0.2 : 0));
                var b = (byte)(colors[2] + index * 10);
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
