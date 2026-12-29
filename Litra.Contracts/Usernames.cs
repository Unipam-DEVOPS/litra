namespace Litra.Contracts;

public static class Usernames
{
    public const int MaxLength = 32;
    public const string Hint = "Usa da 3 a 32 caratteri. Inizia con una lettera o un numero. Sono ammessi anche punto, trattino e trattino basso.";

    public static string Normalize(string? value) => (value ?? "").Trim().ToLowerInvariant();

    public static bool IsValid(string? value)
    {
        var name = value?.Trim() ?? "";
        return name.Length is >= 3 and <= MaxLength && char.IsAsciiLetterOrDigit(name[0])
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
    }

    // Un indirizzo precedente può restare invariato quando si modificano i permessi.
    public static bool IsUnchangedEmail(string? value, string? previous) =>
        previous is not null && previous.Contains('@') && Normalize(value) == Normalize(previous);
}
