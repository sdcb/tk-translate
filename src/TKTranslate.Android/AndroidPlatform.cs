using System.Text;
using Android.Content;
using Android.Content.PM;
using Android.Security.Keystore;
using AndroidX.Core.Content;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using TKTranslate.Platform;
using TKTranslate.Updates;

namespace TKTranslate.Android;

/// <summary>
/// The API keys sealed with AES-256-GCM under a key that lives in the Android Keystore (adapted from Octopus'
/// KeystoreMobileStore): the key never leaves the keystore, so a copy of the settings is of no use on another phone.
/// The settings file holds Base64 of [IV length][IV][ciphertext + tag].
/// </summary>
internal sealed class KeystoreSecretProtector : ISecretProtector
{
    private const string Provider = "AndroidKeyStore";
    private const string Alias = "tktranslate.secrets";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int TagBits = 128;
    private readonly Lock _gate = new();

    public string Description => "使用 Android Keystore 加密后保存在本机";

    public string? Protect(string id, string secret)
    {
        byte[] iv, cipherText;
        lock (_gate)
        {
            var cipher = Cipher.GetInstance(Transformation)!;
            // The keystore picks the IV: a key made with randomized encryption refuses one given by the caller.
            cipher.Init(CipherMode.EncryptMode, Key());
            iv = cipher.GetIV()!;
            cipherText = cipher.DoFinal(Encoding.UTF8.GetBytes(secret))!;
        }
        var sealedBytes = new byte[1 + iv.Length + cipherText.Length];
        sealedBytes[0] = (byte)iv.Length;
        iv.CopyTo(sealedBytes, 1);
        cipherText.CopyTo(sealedBytes, 1 + iv.Length);
        return Convert.ToBase64String(sealedBytes);
    }

    public string Unprotect(string id, string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return string.Empty;
        }
        try
        {
            var sealedBytes = Convert.FromBase64String(stored);
            if (sealedBytes.Length < 2 || sealedBytes[0] == 0 || sealedBytes.Length <= 1 + sealedBytes[0])
            {
                return string.Empty;
            }
            var iv = sealedBytes.AsSpan(1, sealedBytes[0]).ToArray();
            var cipherText = sealedBytes.AsSpan(1 + iv.Length).ToArray();
            lock (_gate)
            {
                var cipher = Cipher.GetInstance(Transformation)!;
                cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(TagBits, iv));
                return Encoding.UTF8.GetString(cipher.DoFinal(cipherText)!);
            }
        }
        // The keystore key is gone (data restored to another phone): the key has to be entered again.
        catch (Exception e) when (e is FormatException or GeneralSecurityException or Java.Lang.IllegalStateException)
        {
            return string.Empty;
        }
    }

    public void Delete(string id)
    {
    }

    private static IKey Key()
    {
        var store = KeyStore.GetInstance(Provider)!;
        store.Load(null);
        if (store.GetKey(Alias, null) is { } existing)
        {
            return existing;
        }
        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        generator.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build());
        return generator.GenerateKey()!;
    }
}

/// <summary>
/// Installs a downloaded APK through the system installer (adapted from Octopus' AndroidUpdatePlatform). Android asks
/// the person first, and only takes an APK signed with the same key as the installed app.
/// </summary>
internal sealed class AndroidUpdateInstaller(Context context) : IUpdateInstaller
{
    /// <summary>The FileProvider's authority: AndroidManifest.xml declares it with the same name.</summary>
    private string Authority => context.PackageName + ".updates";

    public string Target => "android";

    /// <summary>Only release-signed APKs are offered; a debug-signed one could not install over this app.</summary>
    public string PackageSuffix => "-android.apk";

    public string Location => context.PackageName ?? "com.sdcb.tktranslate";

    public bool QuitsApp => false;

    public InstallKind Detect()
    {
        // A debug-signed build (no release keystore in CI) cannot be updated in place by a release-signed APK.
        try
        {
            var flags = (ApplicationInfoFlags)(context.ApplicationInfo?.Flags ?? 0);
            return flags.HasFlag(ApplicationInfoFlags.Debuggable) ? InstallKind.Portable : InstallKind.Installed;
        }
        catch (Java.Lang.Exception)
        {
            return InstallKind.Installed;
        }
    }

    public Task<string> PrepareAsync(string package, string workDirectory, CancellationToken cancellationToken)
    {
        if (!package.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateInstallException($"不是 Android 安装包：{Path.GetFileName(package)}");
        }
        return Task.FromResult(package);
    }

    public void LaunchInstall(string prepared, InstallRequest request)
    {
        // Since Android 8 each app must be allowed to install apps; the first time, open that switch for this app.
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && !context.PackageManager!.CanRequestPackageInstalls())
        {
            var settings = new Intent(global::Android.Provider.Settings.ActionManageUnknownAppSources,
                                      global::Android.Net.Uri.Parse("package:" + context.PackageName));
            settings.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(settings);
            throw new UpdateInstallException("请允许 TKTranslate 安装应用，然后再点一次「更新」。");
        }
        var uri = FileProvider.GetUriForFile(context, Authority, new Java.IO.File(prepared));
        var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, "application/vnd.android.package-archive");
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
        context.StartActivity(intent);
    }
}
