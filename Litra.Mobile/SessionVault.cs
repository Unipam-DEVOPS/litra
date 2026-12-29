namespace Litra.Mobile;

// La destinazione MAUI seleziona la classe in Platforms/Android o Platforms/iOS.
internal static class SessionVault
{
#if ANDROID || IOS
    internal static bool IsAvailable => BiometricSession.IsAvailable();
    internal static bool HasSession => BiometricSession.HasSession;
    internal static Task SaveAsync(string json) => BiometricSession.SaveAsync(json);
    internal static Task<string> UnlockAsync() => BiometricSession.UnlockAsync();
    internal static void Clear() => BiometricSession.Clear();
#else
    internal static bool IsAvailable => false;
    internal static bool HasSession => false;
    internal static Task SaveAsync(string json) => throw new PlatformNotSupportedException();
    internal static Task<string> UnlockAsync() => throw new PlatformNotSupportedException();
    internal static void Clear() { }
#endif
}
