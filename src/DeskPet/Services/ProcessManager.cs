using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace DeskPet.Services;

/// <summary>
/// Manages the Node.js AI microservice subprocess lifecycle:
/// spawn, readiness wait, health monitoring, crash restart (exponential backoff),
/// degradation fallback, and graceful shutdown.
/// </summary>
public class ProcessManager : IDisposable
{
    private Process? _process;
    private int _port;
    private int _consecutiveFailures;
    private CancellationTokenSource? _monitorCts;
    private readonly string _nodeWorkingDir;

    public event Action<string>? OnStatusMessage;
    public event Action<bool>? OnReady;           // true=healthy, false=degraded
    public event Action<int>? OnPortReady;

    public int Port => _port;
    public bool IsReady => _port > 0 && _process is { HasExited: false };

    public ProcessManager(string nodeWorkingDir)
    {
        _nodeWorkingDir = nodeWorkingDir;
    }

    /// <summary>Absolute path to the Node.js microservice working directory.</summary>
    public string WorkingDirectory => _nodeWorkingDir;

    public async Task StartAsync(string apiKey, string model, string baseUrl,
        CancellationToken ct = default)
    {
        // Start fresh
        StopProcess();
        _consecutiveFailures = 0;

        await TrySpawnAsync(apiKey, model, baseUrl, ct);
    }

    private async Task TrySpawnAsync(string apiKey, string model, string baseUrl,
        CancellationToken ct, bool isRetry = false)
    {
        if (isRetry)
        {
            _consecutiveFailures++;
            var delayMs = Math.Min(1000 * (1 << (_consecutiveFailures - 1)), 8000); // 1/2/4/8s cap
            Log.Warning("ProcessManager retry {Count}/{Max} after {Delay}ms",
                _consecutiveFailures, 5, delayMs);
            OnStatusMessage?.Invoke($"AI 服务离线，{_consecutiveFailures}/5 次重试…");
            await Task.Delay(delayMs, ct);
        }

        if (_consecutiveFailures >= 5)
        {
            Log.Error("ProcessManager max retries reached, degrading");
            OnStatusMessage?.Invoke("AI 服务不可用，使用预设回复（点击重试）");
            OnReady?.Invoke(false);
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            Arguments = "--import tsx src/server.ts",
            WorkingDirectory = _nodeWorkingDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        // Inject DeepSeek config as env vars (the microservice reads DEEPSEEK_*).
        startInfo.Environment["DEEPSEEK_API_KEY"] = apiKey;
        startInfo.Environment["DEEPSEEK_BASE_URL"] = baseUrl;
        startInfo.Environment["DEEPSEEK_MODEL"] = model;
        startInfo.Environment["LOG_LEVEL"] = "info";
        // Host MUST stay 127.0.0.1 (no external exposure)
        startInfo.Environment["HOST"] = "127.0.0.1";
        // Port 0 = OS-assigned (service prints it to stdout)

        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        // Capture the resolved port from service stdout.
        var portTcs = new TaskCompletionSource<int>();
        _process.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            Log.Debug("Node stdout: {Line}", e.Data);
            var m = System.Text.RegularExpressions.Regex.Match(
                e.Data, @"listening on http://127\.0\.0\.1:(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var p))
                portTcs.TrySetResult(p);
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                Log.Warning("Node stderr: {Line}", e.Data);
        };

        _process.Exited += (_, _) =>
        {
            Log.Warning("Node subprocess exited");
            if (_monitorCts is { IsCancellationRequested: false })
                _ = TrySpawnAsync(apiKey, model, baseUrl, ct, isRetry: true);
        };

        try
        {
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            // Wait for the service to print its listening address (10s timeout).
            var timeout = Task.Delay(10_000, ct);
            var done = await Task.WhenAny(portTcs.Task, timeout);
            if (done == timeout)
            {
                Log.Error("ProcessManager timed out waiting for service port print");
                StopProcess();
                await TrySpawnAsync(apiKey, model, baseUrl, ct, isRetry: true);
                return;
            }

            _port = portTcs.Task.Result;
            OnPortReady?.Invoke(_port);

            // Poll /api/health until it responds (10s max).
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            for (var i = 0; i < 10; i++)
            {
                try
                {
                    var resp = await client.GetAsync($"http://127.0.0.1:{_port}/api/health", ct);
                    if (resp.IsSuccessStatusCode)
                    {
                        _consecutiveFailures = 0;
                        OnStatusMessage?.Invoke($"AI 服务就绪 (端口 {_port})");
                        OnReady?.Invoke(true);
                        StartMonitor();
                        return;
                    }
                }
                catch { /* not ready yet */ }
                await Task.Delay(500, ct);
            }

            Log.Error("ProcessManager health check timeout");
            StopProcess();
            await TrySpawnAsync(apiKey, model, baseUrl, ct, isRetry: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error(ex, "ProcessManager spawn failed");
            StopProcess();
            await TrySpawnAsync(apiKey, model, baseUrl, ct, isRetry: true);
        }
    }

    private void StartMonitor()
    {
        _monitorCts?.Cancel();
        _monitorCts = new CancellationTokenSource();
        var ct = _monitorCts.Token;

        _ = Task.Run(async () =>
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(5000, ct);
                try
                {
                    var resp = await client.GetAsync(
                        $"http://127.0.0.1:{_port}/api/health", ct);
                    if (!resp.IsSuccessStatusCode)
                        Log.Warning("Health check returned {Status}", (int)resp.StatusCode);
                }
                catch (TaskCanceledException) { break; }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Health check failed — subprocess may be dead");
                    break;
                }
            }
        }, ct);
    }

    public void StopProcess()
    {
        _monitorCts?.Cancel();
        if (_process is { HasExited: false })
        {
            try
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(3000);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Process kill failed");
            }
        }
        _process?.Dispose();
        _process = null;
        _port = 0;
    }

    public void Dispose()
    {
        _monitorCts?.Cancel();
        StopProcess();
        _monitorCts?.Dispose();
    }
}
