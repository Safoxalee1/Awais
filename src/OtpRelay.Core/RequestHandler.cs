namespace OtpRelay.Core;

public class RequestHandler
{
    private readonly ICodeSource _codes;
    private readonly HashSet<string> _authorized;

    public RequestHandler(ICodeSource codes, IEnumerable<string> authorizedNames)
    {
        _codes = codes;
        _authorized = authorizedNames
            .Select(n => n.Trim())
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Returns the reply to send, or null to stay silent.</summary>
    public string? Handle(ChatMessage message)
    {
        // The whole saved name must match. WhatsApp shows unsaved people as "~ Name".
        if (!_authorized.Contains(message.Sender.Trim())) return null;

        var parts = message.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !parts[0].Equals("otp", StringComparison.OrdinalIgnoreCase)) return null;

        var query = parts[1];
        var matches = _codes.FindAccounts(query);

        // A full address, or the full part before "@", wins over a partial match.
        var exact = matches.Where(a =>
            a.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith(query + "@", StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) matches = exact;

        if (matches.Count == 0) return $"No account matches '{query}'.";
        if (matches.Count > 1) return $"{matches.Count} accounts match '{query}'. Send the full email address.";

        var code = _codes.GetCode(matches[0]);
        if (code is null) return $"Could not read the code for {matches[0]}. Try again.";

        var reply = $"{code.Account}\nCode: {code.Code} (valid {code.SecondsLeft}s)";
        if (code.SecondsLeft < 10 && code.NextCode is not null) reply += $"\nNext: {code.NextCode}";
        return reply;
    }
}
