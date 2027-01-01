using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WriteLark.Ai;
using WriteLark.Contracts;

namespace WriteLark.App.Services;

/// <summary>Who rewrites and advises after a click. Auto: the service if there is one, the local model when it does not answer.</summary>
public enum AiSource { Auto, Local, Api }

/// <summary>A choice for one site or program. Null = decide automatically.</summary>
public sealed record ToneLock(WritingMode? Mode, int? Level);

public sealed record AppSettings
{
    public bool Live { get; init; } = true;
    public bool Deep { get; init; } = true;
    public bool Completion { get; init; } = true;
    public bool InWord { get; init; } = true;
    public bool InApps { get; init; } = true;
    public WritingMode? Mode { get; init; }
    public int? Level { get; init; }
    public string Citation { get; init; } = "";
    public string Section { get; init; } = "";
    public Dictionary<string, ToneLock> Locks { get; init; } = [];
    public List<string> Words { get; init; } = [];
    public List<string> OffAt { get; init; } = [];
    public string Hotkey { get; init; } = "Ctrl+Alt+G";
    public string ModelPath { get; init; } = "";     // "" = the best one that is found
    public string ModelFolder { get; init; } = "";   // "" = AIModels on a drive, else data\models
    public int ModelIdleMinutes { get; init; } = 10;
    public bool CloudOn { get; init; }               // up to 0.1.0
    public AiSource? Source { get; init; }
    /// <summary>Who switched the service off in an older version keeps it off.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public AiSource UsedSource => Source ?? (CloudOn || ApiUrl.Length == 0 ? AiSource.Auto : AiSource.Local);
    public bool CloudSeesPage { get; init; }
    public string ApiUrl { get; init; } = "";
    public string ApiModel { get; init; } = "";
    public string ApiKey { get; init; } = "";        // encrypted for this Windows user
    public ApiKind? ApiType { get; init; }           // null = from the address
    public string Theme { get; init; } = "system";
    public bool Welcomed { get; init; }
}

public sealed class SettingsStore
{
    private readonly string _file;
    private readonly Lock _gate = new();
    public AppSettings Current { get; private set; }
    /// <summary>Raised on the thread that made the change.</summary>
    public event Action<AppSettings, AppSettings>? Changed;

    public SettingsStore(string file)
    {
        _file = file; Current = new();
        try { if (File.Exists(file)) Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), WlJson.Options) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { AppLog.Error("settings", e); try { File.Copy(file, file + ".damaged", true); } catch (IOException) { } }
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings before, after;
        lock (_gate)
        {
            before = Current; after = change(before); if (ReferenceEquals(before, after)) return;
            Current = after;
            try { File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(after, WlJson.Options)); File.Move(_file + ".tmp", _file, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("settings", e); }
        }
        Changed?.Invoke(before, after);
    }

    public static string Protect(string key) => key.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
    /// <summary>"" when the folder came from another computer: the key must be entered again there.</summary>
    public static string Unprotect(string data)
    {
        try { return data.Length == 0 ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(data), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }
    }

    public CloudConfig? Cloud()
    {
        var s = Current; if (s.UsedSource == AiSource.Local || s.ApiUrl.Length == 0 || s.ApiModel.Length == 0) return null;
        return new CloudConfig(s.ApiUrl, Unprotect(s.ApiKey), s.ApiModel, s.ApiType ?? Providers.KindOf(s.ApiUrl));
    }
}
