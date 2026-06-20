using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeskPet.Services;

/// <summary>
/// Windows DPAPI per-user encrypted storage for the DeepSeek API key.
/// Writes to %APPDATA%/DeskPet/config.json (scoped to current user, DPAPI-locked machine key).
/// </summary>
public class SecretStore
{
    private static readonly string StoreDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskPet");

    private static readonly string StoreFile = Path.Combine(StoreDir, "config.json");

    public static void Save(string apiKey)
    {
        Directory.CreateDirectory(StoreDir);
        var plain = JsonSerializer.Serialize(new { apiKey });
        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plain),
            optionalEntropy: null,
            DataProtectionScope.CurrentUser);
        File.WriteAllText(StoreFile, Convert.ToBase64String(bytes));
    }

    public static string Load()
    {
        if (!File.Exists(StoreFile)) return string.Empty;
        try
        {
            var b64 = File.ReadAllText(StoreFile).Trim();
            var encrypted = Convert.FromBase64String(b64);
            var plain = ProtectedData.Unprotect(
                encrypted,
                optionalEntropy: null,
                DataProtectionScope.CurrentUser);
            var json = JsonDocument.Parse(plain);
            return json.RootElement.GetProperty("apiKey").GetString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static void SaveBaseUrl(string baseUrl)
    {
        Directory.CreateDirectory(StoreDir);
        var existing = LoadFull();
        var apiKey = existing.TryGetValue("apiKey", out var ak) && ak.ValueKind == JsonValueKind.String
            ? ak.GetString() ?? ""
            : "";
        existing["baseUrl"] = JsonSerializer.SerializeToElement(baseUrl);
        var plain = JsonSerializer.Serialize(new { apiKey, baseUrl });
        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plain),
            optionalEntropy: null,
            DataProtectionScope.CurrentUser);
        File.WriteAllText(StoreFile, Convert.ToBase64String(bytes));
    }

    public static string LoadBaseUrl()
    {
        var full = LoadFull();
        return full.TryGetValue("baseUrl", out var e) && e.ValueKind == JsonValueKind.String
            ? e.GetString() ?? ""
            : "";
    }

    private static Dictionary<string, JsonElement> LoadFull()
    {
        if (!File.Exists(StoreFile)) return new();
        try
        {
            var b64 = File.ReadAllText(StoreFile).Trim();
            var encrypted = Convert.FromBase64String(b64);
            var plain = ProtectedData.Unprotect(
                encrypted, optionalEntropy: null,
                DataProtectionScope.CurrentUser);
            var doc = JsonDocument.Parse(plain);
            var dict = new Dictionary<string, JsonElement>();
            foreach (var prop in doc.RootElement.EnumerateObject())
                dict[prop.Name] = prop.Value.Clone();
            return dict;
        }
        catch { return new(); }
    }
}
