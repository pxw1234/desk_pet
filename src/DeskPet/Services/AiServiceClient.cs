using System;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace DeskPet.Services;

public class AiServiceClient
{
    private readonly string _baseUrl; // e.g. http://127.0.0.1:PORT
    private readonly HttpClient _http;

    public AiServiceClient(int port) : this($"http://127.0.0.1:{port}") { }

    public AiServiceClient(string baseUrl)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    public string BaseUrl => _baseUrl;

    // ── HTTP endpoints ────────────────────────────────────────────

    public async Task<(string reply, string sessionId, JsonElement? usage)> ChatAsync(
        string prompt, string? sessionId = null, string? systemPrompt = null,
        string permissionMode = "default", CancellationToken ct = default)
    {
        var req = Json(new { prompt, sessionId, systemPrompt, permissionMode });
        var resp = await _http.PostAsync($"{_baseUrl}/api/chat", req, ct);
        resp.EnsureSuccessStatusCode();
        var json = await ReadJson(resp);
        var reply = json.GetProperty("reply").GetString() ?? "";
        var sid = json.TryGetProperty("sessionId", out var s) ? s.GetString() ?? "" : "";
        var usage = json.TryGetProperty("usage", out var u) ? u : null as JsonElement?;
        return (reply, sid, usage);
    }

    public async Task<string> CreateSessionAsync(string? systemPrompt = null,
        string permissionMode = "default")
    {
        var req = Json(new { systemPrompt, permissionMode });
        var resp = await _http.PostAsync($"{_baseUrl}/api/session", req);
        resp.EnsureSuccessStatusCode();
        var json = await ReadJson(resp);
        return json.GetProperty("sessionId").GetString() ?? "";
    }

    public async Task<JsonElement> GetSessionHistoryAsync(string sessionId)
    {
        var resp = await _http.GetAsync($"{_baseUrl}/api/session/{sessionId}/history");
        resp.EnsureSuccessStatusCode();
        return await ReadJson(resp);
    }

    public async Task<bool> ClearSessionAsync(string sessionId)
    {
        var resp = await _http.DeleteAsync($"{_baseUrl}/api/session/{sessionId}");
        return resp.IsSuccessStatusCode;
    }

    public async Task<JsonElement> ListToolsAsync()
    {
        var resp = await _http.GetAsync($"{_baseUrl}/api/tools");
        resp.EnsureSuccessStatusCode();
        return await ReadJson(resp);
    }

    public async Task<(string result, bool success)> ExecuteToolAsync(
        string tool, JsonElement args, string? sessionId = null)
    {
        var req = Json(new { tool, args, sessionId });
        var resp = await _http.PostAsync($"{_baseUrl}/api/tool/execute", req);
        resp.EnsureSuccessStatusCode();
        var json = await ReadJson(resp);
        var result = json.GetProperty("result").GetString() ?? "";
        var success = json.GetProperty("success").GetBoolean();
        return (result, success);
    }

    public async Task<(string previous, string current)> SetModelAsync(string model)
    {
        var req = Json(new { model });
        var resp = await _http.PostAsync($"{_baseUrl}/api/config/model", req);
        resp.EnsureSuccessStatusCode();
        var json = await ReadJson(resp);
        return (json.GetProperty("previous").GetString() ?? "",
                json.GetProperty("current").GetString() ?? "");
    }

    public async Task<(string previous, string current)> SetPermissionAsync(string mode)
    {
        var req = Json(new { mode });
        var resp = await _http.PostAsync($"{_baseUrl}/api/config/permission", req);
        resp.EnsureSuccessStatusCode();
        var json = await ReadJson(resp);
        return (json.GetProperty("previous").GetString() ?? "",
                json.GetProperty("current").GetString() ?? "");
    }

    public async Task<bool> HealthAsync()
    {
        try
        {
            var resp = await _http.GetAsync($"{_baseUrl}/api/health");
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    // ── WebSocket streaming ───────────────────────────────────────

    /// <summary>
    /// Opens a streaming chat connection. Calls the provided delegates on each
    /// server event. Returns once the 'done' or 'error' event arrives.
    ///
    /// In manual mode, onToolRequest SHOULD present a UI approval dialog and
    /// call SendToolApprovalAsync (via the returned client reference).
    /// </summary>
    public async Task ChatStreamAsync(
        string prompt,
        string? sessionId,
        string? systemPrompt,
        string permissionMode,
        Func<string, Task> onToken,
        Func<string, string, JsonElement, Task> onToolRequest,
        Func<string, string, bool, Task> onToolResult,
        Func<string, JsonElement?, Task> onDone,
        Func<string, string, Task> onError,
        CancellationToken ct = default)
    {
        var wsUrl = _baseUrl.Replace("http://", "ws://") + "/api/stream";
        using var ws = new ClientWebSocket();

        await ws.ConnectAsync(new Uri(wsUrl), ct);

        // Send chat message
        var chatMsg = JsonSerializer.Serialize(new
        {
            type = "chat", prompt, sessionId, systemPrompt, permissionMode
        });
        await ws.SendAsync(
            new ArraySegment<byte>(Encoding.UTF8.GetBytes(chatMsg)),
            WebSocketMessageType.Text, endOfMessage: true, ct);

        // Read loop
        var buffer = new byte[8192];
        var sb = new StringBuilder();
        while (ws.State == WebSocketState.Open)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (result.EndOfMessage)
            {
                var json = JsonDocument.Parse(sb.ToString());
                var type = json.RootElement.GetProperty("type").GetString();
                sb.Clear();

                switch (type)
                {
                    case "token":
                        var content = json.RootElement.GetProperty("content").GetString() ?? "";
                        await onToken(content);
                        break;
                    case "tool_request":
                        var callId = json.RootElement.GetProperty("callId").GetString() ?? "";
                        var toolName = json.RootElement.GetProperty("tool").GetString() ?? "";
                        var toolInput = json.RootElement.TryGetProperty("input", out var inp)
                            ? inp : JsonDocument.Parse("{}").RootElement;
                        await onToolRequest(callId, toolName, toolInput);
                        break;
                    case "tool_result":
                        var trCallId = json.RootElement.TryGetProperty("callId", out var tcid)
                            ? tcid.GetString() ?? "" : "";
                        var trResult = json.RootElement.TryGetProperty("result", out var trr)
                            ? trr.GetString() ?? "" : "";
                        var trSuccess = json.RootElement.TryGetProperty("success", out var trs)
                            && trs.GetBoolean();
                        await onToolResult(trCallId, trResult, trSuccess);
                        break;
                    case "done":
                        var sid = json.RootElement.GetProperty("sessionId").GetString() ?? "";
                        var usage = json.RootElement.TryGetProperty("usage", out var u)
                            ? u : null as JsonElement?;
                        await onDone(sid, usage);
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", ct);
                        return;
                    case "error":
                        var code = json.RootElement.TryGetProperty("code", out var ec)
                            ? ec.GetString() ?? "" : "";
                        var msg = json.RootElement.TryGetProperty("message", out var em)
                            ? em.GetString() ?? "" : "";
                        await onError(code, msg);
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "error", ct);
                        return;
                }
            }
        }
    }

    // ── helpers ───────────────────────────────────────────────

    private static StringContent Json(object obj)
    {
        var json = JsonSerializer.Serialize(obj);
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static async Task<JsonElement> ReadJson(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement;
    }
}
