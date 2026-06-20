using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeskPet.Services;

/// <summary>
/// DPAPI-encrypted per-user config. All fields (apiKey, baseUrl, model, systemPrompt)
/// stored in one file under %APPDATA%/DeskPet/config.json.
/// </summary>
public static class SecretStore
{
    private static readonly string StoreDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskPet");

    private static readonly string StoreFile = Path.Combine(StoreDir, "config.json");

    public static void SaveApiKey(string apiKey) => Patch("apiKey", apiKey);
    public static string LoadApiKey() => TryGet("apiKey");

    public static void SaveBaseUrl(string url) => Patch("baseUrl", url);
    public static string LoadBaseUrl() => TryGet("baseUrl", "https://api.deepseek.com/anthropic");

    public static void SaveModel(string model) => Patch("model", model);
    public static string LoadModel() => TryGet("model", "deepseek-v4-pro");

    public static void SaveSystemPrompt(string prompt) => Patch("systemPrompt", prompt);
    public static string LoadSystemPrompt() => TryGet("systemPrompt",
        "你是一只住在Windows桌面的小猫桌宠，说话带喵，喜爱卖萌，偶尔高冷。");

    private static void Patch(string key, string value)
    {
        var all = LoadAll();
        all[key] = value;
        Persist(all);
    }

    private static string TryGet(string key, string fallback = "")
    {
        var all = LoadAll();
        return all.TryGetValue(key, out var v) ? v : fallback;
    }

    private static Dictionary<string, string> LoadAll()
    {
        if (!File.Exists(StoreFile)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var b64 = File.ReadAllText(StoreFile).Trim();
            var encrypted = Convert.FromBase64String(b64);
            var plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain)
                   ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    private static void Persist(Dictionary<string, string> all)
    {
        Directory.CreateDirectory(StoreDir);
        var plain = JsonSerializer.Serialize(all);
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
        File.WriteAllText(StoreFile, Convert.ToBase64String(bytes));
    }
}
