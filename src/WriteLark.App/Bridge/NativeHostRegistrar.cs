using System.Text.Json;
using Microsoft.Win32;
using WriteLark.App.Services;
using WriteLark.Contracts;

namespace WriteLark.App.Bridge;

/// <summary>Tells Chrome and Edge where our messaging host is. Must run outside a packaged parent process, which redirects HKCU.</summary>
public static class NativeHostRegistrar
{
    private static readonly string[] Browsers = [@"Software\Google\Chrome\NativeMessagingHosts\", @"Software\Microsoft\Edge\NativeMessagingHosts\"];

    /// <summary>Run at every start, because a portable folder may have moved.</summary>
    public static void Register(AppPaths paths)
    {
        try
        {
            if (!File.Exists(paths.Host)) return;
            var manifest = Path.Combine(paths.Data, Brand.NativeHostName + ".json"); var text = Build(paths.Host);
            if (!File.Exists(manifest) || File.ReadAllText(manifest) != text) { File.WriteAllText(manifest + ".tmp", text); File.Move(manifest + ".tmp", manifest, true); }
            foreach (var b in Browsers) { using var key = Registry.CurrentUser.CreateSubKey(b + Brand.NativeHostName); if (key.GetValue(null) as string != manifest) key.SetValue(null, manifest); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { AppLog.Error("host", e); }
    }

    public static void Unregister() { foreach (var b in Browsers) Registry.CurrentUser.DeleteSubKey(b + Brand.NativeHostName, false); }

    internal static string Build(string host) => JsonSerializer.Serialize(new { name = Brand.NativeHostName, description = "WriteLark browser connection", path = host, type = "stdio", allowed_origins = new[] { Brand.ExtensionOrigin } }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
