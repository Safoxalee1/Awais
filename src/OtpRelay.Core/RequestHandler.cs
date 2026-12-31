namespace OtpRelay.Core;

public class RequestHandler
{
    private readonly ICodeSource _codes;
    private readonly string _botName;
    private readonly HashSet<string> _authorized;

    public RequestHandler(ICodeSource codes, string botName, IEnumerable<string> authorizedNames)
    {
        _codes = codes;
        _botName = botName;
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

        var request = RequestParser.Parse(message.Text, _botName);
        if (request is null) return null;

        var code = _codes.GetCode(request);
        return code is null
            ? $"Could not get the {request.Platform} code for {request.Email}."
            : Format(code);
    }

    public static string Format(OtpCode code) =>
        code.NextCode is null ? $"now code {code.Code}" : $"now code {code.Code} next is {code.NextCode}";
}
