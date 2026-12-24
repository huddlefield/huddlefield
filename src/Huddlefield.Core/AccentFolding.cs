using System.Globalization;
using System.Text;

namespace Huddlefield.Core;

/// <summary>
/// Removes accents ("Zoë Müller" → "Zoe Muller") so name matching and redaction treat both spellings alike.
/// </summary>
/// <remarks>
/// It needs Unicode decomposition, which .NET takes from ICU on Linux and macOS. Without ICU (no libicu package, or
/// <c>DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1</c>) <see cref="string.Normalize(NormalizationForm)"/> leaves "é" whole,
/// so "Jose" would no longer be redacted for José: a name would reach a model (rule 2). <see cref="Remove"/> therefore
/// fails closed, and callers check <see cref="IsAvailable"/> first to stop with a clear message.
/// </remarks>
public static class AccentFolding
{
    private static readonly Lazy<bool> Available = new(Probe);

    /// <summary>True when accents can be removed on this system.</summary>
    public static bool IsAvailable => Available.Value;

    /// <summary>"José" → "Jose". Letters without a decomposition ("Ł", "ø") stay as they are.</summary>
    /// <exception cref="InvalidOperationException">Accents can't be removed on this system (<see cref="IsAvailable"/>).</exception>
    public static string Remove(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!IsAvailable)
        {
            throw new InvalidOperationException(
                "Accents can't be removed on this system (no ICU), so accented names can't be matched or redacted.");
        }

        return Strip(text);
    }

    private static string Strip(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var kept = decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
        return new string(kept.ToArray()).Normalize(NormalizationForm.FormC);
    }

    // One accented letter from each script range the samples and tests use: Latin-1, Latin Extended-A, Greek.
    private static bool Probe()
    {
        try
        {
            return Strip("éŠά") == "eSα";
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
