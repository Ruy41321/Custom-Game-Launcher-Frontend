using System.Text.Json;
using Android.Security.Keystore;
using GameLauncher.Core.Authentication;
using GameLauncher.Core.Platform;
using GameLauncher.Infrastructure.Configuration;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Microsoft.Extensions.Logging;

namespace GameLauncher.Droid.Platform;

/// <summary>
/// The session, encrypted with a key that lives in the phone's keystore and cannot be read out
/// of it. The file is the nonce followed by the ciphertext.
/// </summary>
internal sealed partial class KeystoreTokenStore(
    IPathProvider paths, ILogger<KeystoreTokenStore> logger) : ITokenStore, IDisposable
{
    private const string Provider = "AndroidKeyStore";
    private const string Alias = "launcher-session";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int NonceBytes = 12;
    private const int TagBits = 128;

    private readonly string _file = Path.Combine(paths.UserDataDirectory, "session.bin");
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<AuthSession?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_file))
        {
            return null;
        }

        try
        {
            byte[] stored =
                await File.ReadAllBytesAsync(_file, cancellationToken).ConfigureAwait(false);

            using Cipher cipher = Cipher.GetInstance(Transformation)!;
            using GCMParameterSpec nonce = new(TagBits, stored, 0, NonceBytes);
            cipher.Init(CipherMode.DecryptMode, Key(), nonce);
            byte[] plain = cipher.DoFinal(stored, NonceBytes, stored.Length - NonceBytes)!;

            AuthSession? session =
                JsonSerializer.Deserialize<AuthSession>(plain, LauncherJsonSerializer.Options);
            return string.IsNullOrEmpty(session?.RefreshToken) ? null : session;
        }
        catch (Exception exception) when (exception is not System.OperationCanceledException)
        {
            // A key the phone dropped, or a damaged file: signing in again repairs both.
            LogUnreadable(logger, exception);
            return null;
        }
    }

    public async Task SaveAsync(AuthSession session, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(session, LauncherJsonSerializer.Options);

            using Cipher cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.EncryptMode, Key());
            byte[] stored = [.. cipher.GetIV()!, .. cipher.DoFinal(plain)!];

            string temporary = _file + ".tmp";
            await File.WriteAllBytesAsync(temporary, stored, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, _file, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        File.Delete(_file);
        return Task.CompletedTask;
    }

    public void Dispose() => _lock.Dispose();

    private static IKey Key()
    {
        using KeyStore store = KeyStore.GetInstance(Provider)!;
        store.Load(null);
        if (store.GetKey(Alias, null) is { } existing)
        {
            return existing;
        }

        using KeyGenerator generator =
            KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        generator.Init(new KeyGenParameterSpec.Builder(
                Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .Build());
        return generator.GenerateKey()!;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not read the stored session; signing in again is required.")]
    private static partial void LogUnreadable(ILogger logger, Exception exception);
}
