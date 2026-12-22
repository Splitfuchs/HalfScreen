using System.Runtime.InteropServices;

namespace HalfScreen;

/// Oberflaechensprache. Jeder sichtbare Text steht als T("Deutsch", "English") direkt an seiner Stelle.
internal static class L
{
    [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();

    public static bool German { get; private set; } = SystemIsGerman();

    /// "auto" (Windows-Sprache), "de" oder "en"
    public static void Set(string? language) => German = language?.Trim().ToLowerInvariant() switch
    {
        "de" => true,
        "en" => false,
        _ => SystemIsGerman()
    };

    public static string T(string de, string en) => German ? de : en;

    private static bool SystemIsGerman() => (GetUserDefaultUILanguage() & 0x3FF) == 0x07;
}
