using Foundation;
using LocalAuthentication;
using Microsoft.Maui.Storage;
using Security;

namespace Litra.Mobile;

internal static class BiometricSession
{
    private const string Service = "it.litra.mobile.biometric.v2";
    private const string Marker = "litra.biometric.account.v2";
    private const LAPolicy Biometrics = LAPolicy.DeviceOwnerAuthenticationWithBiometrics;
    private static int _busy;
    private static int _revision;

    // Il portachiavi può sopravvivere alla disinstallazione. Serve anche
    // l'identificativo locale, indipendente dalle credenziali dell'utente.
    private static string Account => Preferences.Default.Get(Marker, "");
    internal static bool HasSession => Account.Length > 0;

    internal static bool IsAvailable()
    {
        using var context = new LAContext();
        return context.CanEvaluatePolicy(Biometrics, out _);
    }

    internal static void Clear()
    {
        Interlocked.Increment(ref _revision);
        var account = Account;
        Preferences.Default.Remove(Marker);
        if (account.Length == 0) return;
        using var context = new LAContext { InteractionNotAllowed = true };
        using var query = new SecRecord(SecKind.GenericPassword)
        {
            Service = Service, Account = account, AuthenticationContext = context
        };
        SecKeyChain.Remove(query);
    }

    internal static async Task SaveAsync(string json)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) throw new OperationCanceledException();
        try
        {
            Clear();
            int revision = Volatile.Read(ref _revision);
            using var context = new LAContext { LocalizedFallbackTitle = "" };
            if (!context.CanEvaluatePolicy(Biometrics, out _)) throw new OperationCanceledException();
            var confirmed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            context.EvaluatePolicy(Biometrics, "Conferma per attivare l’accesso biometrico.",
                (success, _) => confirmed.TrySetResult(success));
            if (!await confirmed.Task || revision != Volatile.Read(ref _revision))
                throw new OperationCanceledException();

            var account = Guid.NewGuid().ToString("N");
            var status = await Task.Run(() =>
            {
                // Rimuovi anche eventuali record rimasti da una precedente installazione.
                using var cleanup = new LAContext { InteractionNotAllowed = true };
                using var previous = new SecRecord(SecKind.GenericPassword)
                {
                    Service = Service, AuthenticationContext = cleanup
                };
                SecKeyChain.Remove(previous);
                using var data = NSData.FromString(json);
                using var access = new SecAccessControl(SecAccessible.WhenPasscodeSetThisDeviceOnly,
                    SecAccessControlCreateFlags.BiometryCurrentSet);
                using var item = new SecRecord(SecKind.GenericPassword)
                {
                    Service = Service, Account = account, ValueData = data,
                    AccessControl = access, AuthenticationContext = context
                };
                return SecKeyChain.Add(item);
            });
            if (status != SecStatusCode.Success)
                throw new InvalidOperationException("Impossibile salvare la sessione nel portachiavi.");
            Preferences.Default.Set(Marker, account);
            if (revision != Volatile.Read(ref _revision))
            {
                Clear();
                throw new OperationCanceledException();
            }
        }
        finally { Volatile.Write(ref _busy, 0); }
    }

    internal static async Task<string> UnlockAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) throw new OperationCanceledException();
        try
        {
            int revision = Volatile.Read(ref _revision);
            var account = Account;
            if (account.Length == 0) throw new InvalidOperationException("Accedi con la password.");
            // Un nuovo contesto per ogni tentativo. Il portachiavi autorizza la
            // lettura con Face ID o Touch ID e invalida il dato se cambiano le biometrie.
            var (status, json) = await Task.Run(() =>
            {
                using var context = new LAContext
                {
                    LocalizedReason = "Sblocca la sessione di Litra.",
                    LocalizedFallbackTitle = ""
                };
                using var query = new SecRecord(SecKind.GenericPassword)
                {
                    Service = Service, Account = account, AuthenticationContext = context
                };
                using var data = SecKeyChain.QueryAsData(query, false, out var result);
                using var text = data is null ? null : NSString.FromData(data, NSStringEncoding.UTF8);
                return (result, text?.ToString());
            });
            if (revision != Volatile.Read(ref _revision) || account != Account)
                throw new OperationCanceledException();
            if (status == SecStatusCode.Success && !string.IsNullOrEmpty(json)) return json;
            if (status is SecStatusCode.ItemNotFound or SecStatusCode.Success)
            {
                Clear();
                throw new InvalidOperationException("Sessione non disponibile. Accedi con la password.");
            }
            // Un annullamento o un blocco temporaneo non revoca la sessione.
            throw new OperationCanceledException("Sblocco interrotto. Riprova o usa la password.");
        }
        finally { Volatile.Write(ref _busy, 0); }
    }
}
