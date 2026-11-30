using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TKTranslate.Services;

/// <summary>One remote AI configuration. <see cref="ApiKey"/> is only kept in memory; the file holds it encrypted.</summary>
public sealed class Provider
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;

    /// <summary>The API key protected with DPAPI (current user), Base64. On other systems: Base64 of the plain key.</summary>
    public string? ProtectedKey { get; set; }

    [JsonIgnore]
    public string ApiKey { get; set; } = string.Empty;

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(Model) && !string.IsNullOrWhiteSpace(ApiKey);

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Model : Name;

    public override string ToString() => string.IsNullOrWhiteSpace(Model) ? DisplayName : $"{DisplayName} · {Model}";

    public Provider Clone() => new()
    {
        Id = Id, Name = Name, Endpoint = Endpoint, Model = Model, ProtectedKey = ProtectedKey, ApiKey = ApiKey,
    };
}

public sealed class ProviderFile
{
    public string? ActiveId { get; set; }
    public List<Provider> Providers { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ProviderFile))]
internal sealed partial class ProviderJsonContext : JsonSerializerContext
{
}

/// <summary>The saved providers: <c>%LOCALAPPDATA%\TKTranslate\providers.json</c>.</summary>
public sealed class ProviderStore
{
    private static readonly byte[] s_entropy = Encoding.UTF8.GetBytes("TKTranslate API key");
    private readonly string _path;

    public ProviderStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.DataDirectory, "providers.json");
        Load();
    }

    public List<Provider> Providers { get; private set; } = [];

    public string? ActiveId { get; set; }

    public Provider? Active => Providers.Find(p => p.Id == ActiveId) ?? Providers.FirstOrDefault();

    public event EventHandler? Changed;

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }
            var file = JsonSerializer.Deserialize(File.ReadAllText(_path), ProviderJsonContext.Default.ProviderFile);
            if (file is null)
            {
                return;
            }
            foreach (var p in file.Providers)
            {
                p.ApiKey = Unprotect(p.ProtectedKey);
            }
            Providers = file.Providers;
            ActiveId = file.ActiveId;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged file must not stop the app; the person re-enters the settings.
        }
    }

    public void Save()
    {
        foreach (var p in Providers)
        {
            p.ProtectedKey = Protect(p.ApiKey);
        }
        var json = JsonSerializer.Serialize(new ProviderFile { ActiveId = ActiveId, Providers = Providers }, ProviderJsonContext.Default.ProviderFile);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _path, overwrite: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces every provider (the settings dialog edits copies and hands them back).</summary>
    public void Replace(IEnumerable<Provider> providers, string? activeId)
    {
        Providers = providers.Select(p => p.Clone()).ToList();
        ActiveId = Providers.Any(p => p.Id == activeId) ? activeId : Providers.FirstOrDefault()?.Id;
        Save();
    }

    public void SetActive(string? id)
    {
        if (id == ActiveId || Providers.All(p => p.Id != id))
        {
            return;
        }
        ActiveId = id;
        Save();
    }

    private static string? Protect(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }
        var bytes = Encoding.UTF8.GetBytes(key);
        if (OperatingSystem.IsWindows())
        {
            bytes = ProtectedData.Protect(bytes, s_entropy, DataProtectionScope.CurrentUser);
        }
        return Convert.ToBase64String(bytes);
    }

    private static string Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }
        try
        {
            var bytes = Convert.FromBase64String(value);
            if (OperatingSystem.IsWindows())
            {
                bytes = ProtectedData.Unprotect(bytes, s_entropy, DataProtectionScope.CurrentUser);
            }
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return string.Empty;
        }
    }
}
