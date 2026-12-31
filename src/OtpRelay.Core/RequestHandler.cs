namespace OtpRelay.Core;

/// <summary>The reply texts. {sender}, {platform}, {email}, {code} and {next} are filled in.</summary>
public record Replies
{
    /// <summary>Sent as soon as a request arrives. Empty means off.</summary>
    public string First { get; init; } = "";
    public string Code { get; init; } = "now code {code} next is {next}";
    /// <summary>Used when the next code cannot be read.</summary>
    public string CodeOnly { get; init; } = "now code {code}";
    public string Failed { get; init; } = "Could not get the {platform} code for {email}.";
}

public class RequestHandler
{
    private readonly ICodeSource _codes;
    private readonly string _botName;
    private readonly HashSet<string> _authorized;
    private readonly Replies _replies;

    public RequestHandler(ICodeSource codes, string botName, IEnumerable<string> authorizedNames, Replies? replies = null)
    {
        _codes = codes;
        _botName = botName;
        _replies = replies ?? new Replies();
        _authorized = authorizedNames
            .Select(n => n.Trim())
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The request in the message, or null if it must be ignored.</summary>
    public OtpRequest? Match(ChatMessage message) =>
        // The whole saved name must match. WhatsApp shows unsaved people as "~ Name".
        _authorized.Contains(message.Sender.Trim()) ? RequestParser.Parse(message.Text, _botName) : null;

    public string? FirstReply(ChatMessage message, OtpRequest request) =>
        string.IsNullOrWhiteSpace(_replies.First) ? null : Fill(_replies.First, message, request, null);

    public string Answer(ChatMessage message, OtpRequest request)
    {
        var code = _codes.GetCode(request);
        var template = code is null ? _replies.Failed
            : code.NextCode is null ? _replies.CodeOnly : _replies.Code;
        return Fill(template, message, request, code);
    }

    private static string Fill(string template, ChatMessage message, OtpRequest request, OtpCode? code) =>
        template
            .Replace("{sender}", message.Sender.Trim())
            .Replace("{platform}", request.Platform)
            .Replace("{email}", request.Email)
            .Replace("{code}", code?.Code ?? "")
            .Replace("{next}", code?.NextCode ?? "");
}
