using System.Text.Json;
using System.Text.Json.Serialization;
using TKTranslate.Platform;

namespace TKTranslate.Services;

/// <summary>One remote AI configuration. <see cref="ApiKey"/> is only kept in memory; the file holds it encrypted.</summary>
public sealed class Provider
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;

    /// <summary>What <see cref="ISecretProtector.Protect"/> returned for the API key (a ciphertext or a keystore marker).</summary>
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
    private readonly string _path;

    private readonly ISecretProtector _secrets;

    public ProviderStore(string? path = null, ISecretProtector? secrets = null)
    {
        _secrets = secrets ?? AppPlatform.Secrets;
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
                p.ApiKey = _secrets.Unprotect(p.Id, p.ProtectedKey);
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
            p.ProtectedKey = p.ApiKey.Length == 0 ? null : _secrets.Protect(p.Id, p.ApiKey);
        }
        var json = JsonSerializer.Serialize(new ProviderFile { ActiveId = ActiveId, Providers = Providers }, ProviderJsonContext.Default.ProviderFile);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, json);
        if (!OperatingSystem.IsWindows())
        {
            // Keys may be stored without a keystore here: only this user may read the file.
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        File.Move(temporary, _path, overwrite: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces every provider (the settings dialog edits copies and hands them back).</summary>
    public void Replace(IEnumerable<Provider> providers, string? activeId)
    {
        var next = providers.Select(p => p.Clone()).ToList();
        foreach (var removed in Providers.Where(old => next.All(p => p.Id != old.Id)))
        {
            try
            {
                _secrets.Delete(removed.Id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A secret that cannot be removed is left behind; the provider itself is gone.
            }
        }
        Providers = next;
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
}
