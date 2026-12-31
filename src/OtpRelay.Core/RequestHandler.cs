namespace OtpRelay.Core;

/// <summary>The reply texts. {sender}, {platform}, {email}, {code} and {next} are filled in.</summary>
public record Replies
{
    /// <summary>Sent as soon as an allowed request arrives. Empty means off.</summary>
    public string First { get; init; } = "";
    public string Code { get; init; } = "now code {code} next is {next}";
    /// <summary>Used when the next code cannot be read.</summary>
    public string CodeOnly { get; init; } = "now code {code}";
    public string Failed { get; init; } = "Could not get the {platform} code for {email}.";
    public string Denied { get; init; } =
        "You’re not allowed to access this right now. Please request 48-hour approval from the CEO or Awais to continue.";
}

public class RequestHandler
{
    private readonly ICodeSource _codes;
    private readonly string _botName;
    private readonly ILookup<string, Person> _people;
    private readonly Replies _replies;
    private readonly Grants _grants;
    /// <summary>The last account each refused person asked for, waiting for approval.</summary>
    private readonly Dictionary<string, string> _asked = new(StringComparer.OrdinalIgnoreCase);

    public RequestHandler(ICodeSource codes, string botName, IEnumerable<Person> people,
        Replies? replies = null, Grants? grants = null)
    {
        _codes = codes;
        _botName = botName;
        _replies = replies ?? new Replies();
        _grants = grants ?? new Grants();
        _people = people.Where(p => p.Name.Trim().Length > 0)
            .ToLookup(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Answers a request or command through <paramref name="reply"/>; ignores anything else.</summary>
    public void Handle(ChatMessage message, Action<string> reply)
    {
        // The whole saved name must match. WhatsApp shows unsaved people as "~ Name" or a number.
        var sender = message.Sender.Trim();

        if (RequestParser.ParseCommand(message.Text, _botName) is { } command)
        {
            Run(command, sender, reply);
            return;
        }

        if (RequestParser.Parse(message.Text, _botName) is not { } request) return;
        if (!MayHave(sender, request))
        {
            _asked[sender] = request.Email;
            Say(reply, Fill(_replies.Denied, sender, request, null));
            return;
        }

        Say(reply, Fill(_replies.First, sender, request, null));
        var code = _codes.GetCode(request);
        var template = code is null ? _replies.Failed
            : code.NextCode is null ? _replies.CodeOnly : _replies.Code;
        Say(reply, Fill(template, sender, request, code));
    }

    private bool MayHave(string sender, OtpRequest request) =>
        _grants.Has(sender, request.Email) || _people[sender].Any(p =>
            p.Role is Role.Admin or Role.SuperAdmin ||
            (p.Emails.Contains(request.Email, StringComparer.OrdinalIgnoreCase) &&
             (p.Platform.Trim().Length == 0 || p.Platform.Trim().Equals(request.Platform, StringComparison.OrdinalIgnoreCase))));

    private void Run(AccessCommand command, string sender, Action<string> reply)
    {
        if (!_people[sender].Any(p => p.Role == Role.SuperAdmin))
        {
            reply(_people[sender].Any()
                ? "Only a Super Admin can give or remove access."
                : Fill(_replies.Denied, sender, null, null));
            return;
        }

        if (!command.Allow)
        {
            reply(_grants.Remove(command.Name)
                ? $"Temporary access removed for {command.Name}."
                : $"{command.Name} has no temporary access.");
            return;
        }

        var email = command.Email ?? _asked.GetValueOrDefault(command.Name);
        if (email is null)
        {
            reply($"{command.Name} has not asked for an account. Send: allow {command.Name} email");
            return;
        }

        var until = _grants.Add(command.Name, email, command.Time);
        reply($"{command.Name} may ask for {email} until {until.ToLocalTime():dd/MM/yyyy h:mm tt}.");
    }

    private static void Say(Action<string> reply, string text)
    {
        if (!string.IsNullOrWhiteSpace(text)) reply(text);
    }

    private static string Fill(string template, string sender, OtpRequest? request, OtpCode? code) =>
        template
            .Replace("{sender}", sender)
            .Replace("{platform}", request?.Platform ?? "")
            .Replace("{email}", request?.Email ?? "")
            .Replace("{code}", code?.Code ?? "")
            .Replace("{next}", code?.NextCode ?? "");
}
