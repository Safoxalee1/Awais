using System.Text.RegularExpressions;

namespace OtpRelay.Core;

public static class RequestParser
{
    private static readonly Regex Email = new(@"^[A-Za-z0-9._+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$");

    /// <summary>
    /// Reads "@Bot Name  Platform  email", on one line or several.
    /// Returns null for anything else.
    /// </summary>
    public static OtpRequest? Parse(string text, string botName)
    {
        // WhatsApp wraps mentions in invisible direction marks.
        var clean = Regex.Replace(text, @"\p{Cf}", "");
        var mention = new Regex("@~?" + Regex.Escape(botName) + @"(?=\s|$)", RegexOptions.IgnoreCase);
        if (!mention.IsMatch(clean)) return null;

        var parts = mention.Replace(clean, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !Email.IsMatch(parts[1])) return null;

        return new OtpRequest(parts[0], parts[1].ToLowerInvariant());
    }
}
