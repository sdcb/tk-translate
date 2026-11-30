using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using TKTranslate.Platform;

namespace TKTranslate.Desktop;

/// <summary>Windows: the key encrypted with DPAPI for the current user (the format TKTranslate always used).</summary>
[SupportedOSPlatform("windows")]
internal sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] s_entropy = Encoding.UTF8.GetBytes("TKTranslate API key");

    public string Description => "使用 Windows DPAPI 加密后保存在本机";

    public string? Protect(string id, string secret) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), s_entropy, DataProtectionScope.CurrentUser));

    public string Unprotect(string id, string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return string.Empty;
        }
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), s_entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return string.Empty;
        }
    }

    public void Delete(string id)
    {
    }
}

/// <summary>
/// macOS: the key as a generic password in the login keychain, through Security.framework (ported from Octopus'
/// MacSecretStore; the value never appears on a command line). The settings file keeps only a marker.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class KeychainSecretProtector : ISecretProtector
{
    private const string Marker = "keychain";
    private const string Service = "TKTranslate";
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int ErrSecItemNotFound = -25300;

    private readonly PlainSecretProtector _fallback = new();

    public string Description => "保存在 macOS 钥匙串中";

    public string? Protect(string id, string secret)
    {
        try
        {
            Set(id, secret);
            return Marker;
        }
        catch (IOException)
        {
            return _fallback.Protect(id, secret);
        }
    }

    public string Unprotect(string id, string? stored)
    {
        if (stored != Marker)
        {
            return _fallback.Unprotect(id, stored);
        }
        try
        {
            return Get(id) ?? string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    public void Delete(string id)
    {
        var s = Encoding.UTF8.GetBytes(Service);
        var a = Encoding.UTF8.GetBytes(id);
        var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out _, out var data, out var item);
        if (status != 0)
        {
            return;
        }
        _ = SecKeychainItemFreeContent(IntPtr.Zero, data);
        try
        {
            _ = SecKeychainItemDelete(item);
        }
        finally
        {
            CFRelease(item);
        }
    }

    private static string? Get(string id)
    {
        var s = Encoding.UTF8.GetBytes(Service);
        var a = Encoding.UTF8.GetBytes(id);
        var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out var length, out var data, out var item);
        if (status == ErrSecItemNotFound)
        {
            return null;
        }
        Check(status, "read");
        try
        {
            var bytes = new byte[length];
            Marshal.Copy(data, bytes, 0, (int)length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            _ = SecKeychainItemFreeContent(IntPtr.Zero, data);
            if (item != IntPtr.Zero)
            {
                CFRelease(item);
            }
        }
    }

    private static void Set(string id, string value)
    {
        var s = Encoding.UTF8.GetBytes(Service);
        var a = Encoding.UTF8.GetBytes(id);
        var v = Encoding.UTF8.GetBytes(value);
        var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out _, out var data, out var item);
        if (status == 0)
        {
            _ = SecKeychainItemFreeContent(IntPtr.Zero, data);
            try
            {
                Check(SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)v.Length, v), "change");
            }
            finally
            {
                CFRelease(item);
            }
            return;
        }
        if (status != ErrSecItemNotFound)
        {
            Check(status, "read");
        }
        Check(SecKeychainAddGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, (uint)v.Length, v, out var added), "add");
        if (added != IntPtr.Zero)
        {
            CFRelease(added);
        }
    }

    private static void Check(int status, string what)
    {
        if (status != 0)
        {
            throw new IOException($"The keychain could not {what} the secret (OSStatus {status}).");
        }
    }

    [DllImport(Security)]
    private static extern int SecKeychainFindGenericPassword(IntPtr keychainOrArray, uint serviceNameLength, byte[] serviceName,
        uint accountNameLength, byte[] accountName, out uint passwordLength, out IntPtr passwordData, out IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceNameLength, byte[] serviceName,
        uint accountNameLength, byte[] accountName, uint passwordLength, byte[] passwordData, out IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainItemModifyAttributesAndData(IntPtr itemRef, IntPtr attrList, uint length, byte[] data);

    [DllImport(Security)]
    private static extern int SecKeychainItemDelete(IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}

/// <summary>
/// Linux: the Secret Service (GNOME Keyring, KWallet) through <c>secret-tool</c> from libsecret (as Octopus does). The
/// value goes in on standard input, never on the command line. Used only when secret-tool is installed.
/// </summary>
internal sealed class SecretToolProtector : ISecretProtector
{
    private const string Marker = "secret-service";
    private static readonly string? s_tool = Find();
    private readonly PlainSecretProtector _fallback = new();

    public static bool IsAvailable => s_tool is not null;

    public string Description => "保存在系统密钥环（Secret Service）中";

    public string? Protect(string id, string secret)
    {
        var result = Run(["store", "--label", $"TKTranslate {id}", "service", "TKTranslate", "account", id], secret);
        return result.ExitCode == 0 ? Marker : _fallback.Protect(id, secret);
    }

    public string Unprotect(string id, string? stored)
    {
        if (stored != Marker)
        {
            return _fallback.Unprotect(id, stored);
        }
        var result = Run(["lookup", "service", "TKTranslate", "account", id], null);
        return result.ExitCode == 0 ? result.Output : string.Empty;
    }

    public void Delete(string id) => Run(["clear", "service", "TKTranslate", "account", id], null);

    private static (int ExitCode, string Output) Run(string[] arguments, string? input)
    {
        if (s_tool is null)
        {
            return (-1, string.Empty);
        }
        var startInfo = new ProcessStartInfo(s_tool)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in arguments)
        {
            startInfo.ArgumentList.Add(a);
        }
        try
        {
            using var process = Process.Start(startInfo)!;
            if (input is not null)
            {
                process.StandardInput.Write(input);
            }
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(15000))
            {
                process.Kill();
                return (-1, string.Empty);
            }
            return (process.ExitCode, output);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return (-1, string.Empty);
        }
    }

    private static string? Find()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var path = Path.Combine(dir, "secret-tool");
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }
}
