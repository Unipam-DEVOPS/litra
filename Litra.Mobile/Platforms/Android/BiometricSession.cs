using CryptographicOperations = System.Security.Cryptography.CryptographicOperations;
using System.Text;
using Android.Security.Keystore;
using AndroidX.Biometric;
using AndroidX.Fragment.App;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace Litra.Mobile;

// La sessione resta valida solo fino alla scadenza o alla revoca sul server.
// In Preferences finiscono soltanto IV, testo cifrato e tag di autenticazione.
internal static class BiometricSession
{
    private const string Alias = "it.litra.mobile.session.v2";
    private const string Storage = "litra.biometric.v2";
    private const string Provider = "AndroidKeyStore";
    private const int Strong = BiometricManager.Authenticators.BiometricStrong;
    private const int IvBytes = 12;
    private const int TagBytes = 16;
    private static int _busy;
    private static int _revision;

    internal static bool HasSession => Preferences.Default.ContainsKey(Storage);

    internal static bool IsAvailable()
    {
        try
        {
            return BiometricManager.From(Platform.AppContext).CanAuthenticate(Strong)
                == BiometricManager.BiometricSuccess;
        }
        catch (Java.Lang.Exception) { return false; }
    }

    internal static void Clear()
    {
        Interlocked.Increment(ref _revision);
        Preferences.Default.Remove(Storage);
        try
        {
            using var store = OpenStore();
            if (store.ContainsAlias(Alias)) store.DeleteEntry(Alias);
        }
        catch (Java.Lang.Exception) { /* Il dato cifrato è già stato rimosso. */ }
    }

    internal static Task SaveAsync(string json) =>
        MainThread.InvokeOnMainThreadAsync(async () => { await ProcessAsync(json); });

    internal static Task<string> UnlockAsync() =>
        MainThread.InvokeOnMainThreadAsync(() => ProcessAsync(null));

    private static KeyStore OpenStore()
    {
        var store = KeyStore.GetInstance(Provider)!;
        store.Load(null, null);
        return store;
    }

    private static IKey NewKey()
    {
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes!, Provider)!;
        using var spec = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        spec.SetKeySize(256);
        spec.SetBlockModes(KeyProperties.BlockModeGcm!);
        spec.SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone!);
        spec.SetUserAuthenticationRequired(true);
        // Da API 23 a 29 la conferma a ogni utilizzo è già il valore predefinito.
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            spec.SetUserAuthenticationParameters(0, (int)KeyPropertiesAuthType.BiometricStrong);
        if (OperatingSystem.IsAndroidVersionAtLeast(24))
            spec.SetInvalidatedByBiometricEnrollment(true);
        generator.Init(spec.Build()!);
        return generator.GenerateKey()!;
    }

    private static async Task<string> ProcessAsync(string? json)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
            throw new OperationCanceledException("Verifica biometrica già in corso.");
        bool saving = json is not null;
        try
        {
            if (!IsAvailable()) throw new OperationCanceledException("Biometria non disponibile.");
            if (saving) Clear();
            int revision = Volatile.Read(ref _revision);
            using var store = OpenStore();
            using var key = saving ? NewKey() : store.GetKey(Alias, null)
                ?? throw new InvalidDataException();
            using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            byte[] data = [];
            if (saving)
            {
                cipher.Init(CipherMode.EncryptMode, key);
            }
            else
            {
                data = Convert.FromBase64String(Preferences.Default.Get(Storage, ""));
                if (data.Length <= IvBytes + TagBytes) throw new InvalidDataException();
                using var parameters = new GCMParameterSpec(TagBytes * 8, data[..IvBytes]);
                cipher.Init(CipherMode.DecryptMode, key, parameters);
            }

            var authorized = await ConfirmAsync(cipher, saving);
            if (revision != Volatile.Read(ref _revision)) throw new OperationCanceledException();
            if (saving)
            {
                var iv = authorized.GetIV()!;
                if (iv.Length != IvBytes) throw new InvalidDataException();
                var plain = Encoding.UTF8.GetBytes(json!);
                try
                {
                    var encrypted = authorized.DoFinal(plain)!;
                    Preferences.Default.Set(Storage, Convert.ToBase64String([.. iv, .. encrypted]));
                }
                finally { CryptographicOperations.ZeroMemory(plain); }
                return "";
            }

            var decrypted = authorized.DoFinal(data[IvBytes..])!;
            try { return Encoding.UTF8.GetString(decrypted); }
            finally { CryptographicOperations.ZeroMemory(decrypted); }
        }
        catch (Exception ex) when (ex is KeyPermanentlyInvalidatedException or UnrecoverableKeyException
                                   or BadPaddingException or IllegalBlockSizeException
                                   or InvalidDataException or FormatException)
        {
            Clear();
            throw new InvalidOperationException("Sessione non disponibile. Accedi con la password.", ex);
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or TimeoutException)
        {
            throw new OperationCanceledException("Biometria non disponibile. Riprova o usa la password.", ex);
        }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private static async Task<Cipher> ConfirmAsync(Cipher cipher, bool saving)
    {
        if (Platform.CurrentActivity is not FragmentActivity activity || activity.IsFinishing ||
            activity.IsDestroyed || activity.SupportFragmentManager.IsStateSaved)
            throw new OperationCanceledException();

        var callback = new Callback();
        using var prompt = new BiometricPrompt(activity, callback);
        using var builder = new BiometricPrompt.PromptInfo.Builder();
        builder.SetTitle(saving ? "Attiva l’accesso biometrico" : "Accedi a Litra");
        builder.SetAllowedAuthenticators(Strong);
        builder.SetNegativeButtonText("Annulla");
        using var crypto = new BiometricPrompt.CryptoObject(cipher);
        prompt.Authenticate(builder.Build(), crypto);
        try { return await callback.Completion.Task.WaitAsync(TimeSpan.FromSeconds(90)); }
        catch (TimeoutException)
        {
            prompt.CancelAuthentication();
            throw;
        }
    }

    private sealed class Callback : BiometricPrompt.AuthenticationCallback
    {
        internal TaskCompletionSource<Cipher> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result)
        {
            if (result.CryptoObject?.Cipher is { } cipher) Completion.TrySetResult(cipher);
            else Completion.TrySetCanceled();
        }

        // Un tentativo fallito lascia aperta la finestra Android. Solo l'errore finale la chiude.
        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString)
            => Completion.TrySetCanceled();
    }
}
