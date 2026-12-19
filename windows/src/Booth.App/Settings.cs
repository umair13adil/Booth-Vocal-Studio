using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Booth.Core.Model;

namespace Booth.App;

/// Booth's settings, in %APPDATA%\Booth\settings.json. The Anthropic key is encrypted with Windows DPAPI.
public sealed class Settings
{
    public string Engine { get; set; } = "flstudio";
    public string? FlExe { get; set; }
    public string? ExtraTemplates { get; set; }
    public int ArdourPort { get; set; } = 4820;
    public string LibraryRoot { get; set; } = Library.DefaultRoot;
    public bool RenderPreviews { get; set; } = true;
    public string? ApiKeyProtected { get; set; }

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Booth");
    static string File_ => Path.Combine(Folder, "settings.json");
    public static string KitFile => Path.Combine(Folder, "fl-kit.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(File_)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_), Json) ?? new();
        }
        catch (JsonException) { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(File_, JsonSerializer.Serialize(this, Json));
    }

    public string? ApiKey
    {
        get
        {
            if (string.IsNullOrEmpty(ApiKeyProtected)) return null;
            try
            {
                var data = Convert.FromBase64String(ApiKeyProtected);
                return OperatingSystem.IsWindows()
                    ? Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser))
                    : null;
            }
            catch { return null; }
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) { ApiKeyProtected = null; return; }
            if (!OperatingSystem.IsWindows()) return;   // never store the key in plain text
            ApiKeyProtected = Convert.ToBase64String(
                ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser));
        }
    }
}
