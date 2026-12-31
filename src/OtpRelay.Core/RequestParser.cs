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
        var parts = AfterMention(text, botName);
        if (parts is null || parts.Length != 2 || !Email.IsMatch(parts[1])) return null;

        return new OtpRequest(parts[0], parts[1].ToLowerInvariant());
    }

    /// <summary>Reads "@Bot Name allow Some Person [email] [24h]" and "@Bot Name remove Some Person".</summary>
    public static AccessCommand? ParseCommand(string text, string botName)
    {
        var parts = AfterMention(text, botName);
        if (parts is null || parts.Length < 2) return null;

        var allow = parts[0].Equals("allow", StringComparison.OrdinalIgnoreCase);
        if (!allow && !parts[0].Equals("remove", StringComparison.OrdinalIgnoreCase)) return null;

        var name = parts.Skip(1).ToList();
        var time = Grants.Maximum;
        string? email = null;
        if (allow)
        {
            var hours = Regex.Match(name[^1], @"^(\d{1,4})(h|hr|hrs|hours)$", RegexOptions.IgnoreCase);
            if (hours.Success)
            {
                time = TimeSpan.FromHours(int.Parse(hours.Groups[1].Value));
                name.RemoveAt(name.Count - 1);
            }
            if (name.Count > 0 && Email.IsMatch(name[^1]))
            {
                email = name[^1].ToLowerInvariant();
                name.RemoveAt(name.Count - 1);
            }
        }

        var person = string.Join(" ", name).TrimStart('@').Trim();
        return person.Length == 0 ? null : new AccessCommand(allow, person, time, email);
    }

    private static string[]? AfterMention(string text, string botName)
    {
        // WhatsApp wraps mentions in invisible direction marks.
        var clean = Regex.Replace(text, @"\p{Cf}", "");
        var mention = new Regex("@~?" + Regex.Escape(botName) + @"(?=\s|$)", RegexOptions.IgnoreCase);
        return mention.IsMatch(clean)
            ? mention.Replace(clean, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            : null;
    }
}
