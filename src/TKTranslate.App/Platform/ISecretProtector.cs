using System.Text;

namespace TKTranslate.Platform;

/// <summary>
/// Keeps the API keys safe on this system. <see cref="Protect"/> returns what <c>providers.json</c> stores for a key: a
/// ciphertext (DPAPI, Android Keystore) or a marker when the key itself lives in a system keystore (macOS keychain,
/// Secret Service).
/// </summary>
public interface ISecretProtector
{
    /// <summary>How the key is kept, for the settings page ("使用 Windows DPAPI 加密后保存在本机").</summary>
    string Description { get; }

    /// <summary>Stores <paramref name="secret"/> for <paramref name="id"/>; returns the text to save in the settings file.</summary>
    string? Protect(string id, string secret);

    /// <summary>The secret of <paramref name="id"/> from what <see cref="Protect"/> returned; empty when it cannot be read.</summary>
    string Unprotect(string id, string? stored);

    /// <summary>Forgets the secret of <paramref name="id"/> (a removed provider).</summary>
    void Delete(string id);
}

/// <summary>No protection: Base64 of the key in the settings file. Used where the system offers nothing better.</summary>
public sealed class PlainSecretProtector : ISecretProtector
{
    public string Description => "保存在本机配置文件中（未加密）";

    public string? Protect(string id, string secret) =>
        secret.Length == 0 ? null : Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));

    public string Unprotect(string id, string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return string.Empty;
        }
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(stored));
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    public void Delete(string id)
    {
    }
}
