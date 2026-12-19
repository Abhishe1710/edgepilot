using System.Text.RegularExpressions;

namespace EdgePilot.Core;

/// <summary>
/// Masks obvious personal data before text is sent to a cloud model.
/// It is a safety net, not a substitute for the routing policy that keeps confidential data local.
/// </summary>
public static partial class PrivacyFilter
{
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<!\d)(\+?\d[\d\s-]{8,}\d)(?!\d)")]
    private static partial Regex Phone();

    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string masked = Email().Replace(text, "[email]");
        return Phone().Replace(masked, "[phone]");
    }
}
