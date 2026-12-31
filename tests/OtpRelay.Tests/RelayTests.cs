using OtpRelay.Core;
using Xunit;

public class RelayTests
{
    private const string Request = "@Article Valley\nZoho\nAbigail.ford@thesignage-inc.com";

    private class FakeCodes : ICodeSource
    {
        public OtpCode? Result = new("111222", 20, "333444");
        public OtpCode? GetCode(OtpRequest request) => Result;
    }

    private class FakeChat : IChat
    {
        public List<ChatMessage> Messages = new();
        public List<string> Sent = new();
        public IReadOnlyList<ChatMessage> ReadMessages() => Messages.ToList();
        public void Reply(ChatMessage to, string text) => Sent.Add(text);
    }

    private static readonly Person[] People =
    {
        new() { Name = "Awais", Role = Role.SuperAdmin },
        new() { Name = "Hassaan", Role = Role.Admin },
        new() { Name = "Sarah Chen", Platform = "Zoho", Emails = new[] { "sarah@example.com" } },
    };

    private DateTimeOffset _now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private RequestHandler Handler(FakeCodes? codes = null, Replies? replies = null, Grants? grants = null) =>
        new(codes ?? new FakeCodes(), "Article Valley", People, replies, grants ?? new Grants(null, () => _now));

    private static List<string> Ask(RequestHandler handler, string sender, string text)
    {
        var sent = new List<string>();
        handler.Handle(new("1", sender, text), sent.Add);
        return sent;
    }

    private const string Ok = "now code 111222 next is 333444";
    private static readonly string Denied = new Replies().Denied;

    [Theory]
    [InlineData("Awais", Request)]
    [InlineData("Hassaan", "@\u2068Article Valley\u2069 Zoho abigail.ford@thesignage-inc.com")]
    [InlineData("Sarah Chen", "@Article Valley zoho sarah@example.com")]
    public void Allowed_people_get_current_and_next_code(string sender, string text) =>
        Assert.Equal(new[] { Ok }, Ask(Handler(), sender, text));

    [Theory]
    [InlineData("Someone Else", Request)]
    [InlineData("~ Awais", Request)]
    [InlineData("Sarah Chen", Request)]
    [InlineData("Sarah Chen", "@Article Valley Google sarah@example.com")]
    public void Others_are_told_they_are_not_allowed(string sender, string text) =>
        Assert.Equal(new[] { Denied }, Ask(Handler(), sender, text));

    [Theory]
    [InlineData("Zoho abigail.ford@thesignage-inc.com")]
    [InlineData("@Article Valleys Zoho abigail.ford@thesignage-inc.com")]
    [InlineData("@Article Valley Zoho abigail")]
    [InlineData("@Article Valley please send Zoho abigail.ford@thesignage-inc.com")]
    public void Other_messages_are_ignored(string text) => Assert.Empty(Ask(Handler(), "Awais", text));

    private const string Other = "@Article Valley Zoho other@example.com";

    [Fact]
    public void Approval_covers_only_the_requested_account_for_at_most_48_hours()
    {
        var handler = Handler();
        Ask(handler, "John Doe", Request);
        Ask(handler, "Awais", "@Article Valley allow John Doe 100h");

        _now += TimeSpan.FromHours(47);
        Assert.Equal(new[] { Ok }, Ask(handler, "John Doe", Request));
        Assert.Equal(new[] { Denied }, Ask(handler, "John Doe", Other));

        _now += TimeSpan.FromHours(1);
        Assert.Equal(new[] { Denied }, Ask(handler, "John Doe", Request));
    }

    [Fact]
    public void Approving_someone_who_has_not_asked_needs_the_email()
    {
        var handler = Handler();
        Assert.Contains("has not asked", Assert.Single(Ask(handler, "Awais", "@Article Valley allow John Doe")));

        Ask(handler, "Awais", "@Article Valley allow John Doe other@example.com 2h");
        Assert.Equal(new[] { Ok }, Ask(handler, "John Doe", Other));
    }

    [Theory]
    [InlineData("Hassaan")]
    [InlineData("Sarah Chen")]
    [InlineData("John Doe")]
    public void Only_a_super_admin_can_approve(string sender)
    {
        var handler = Handler();
        Ask(handler, sender, "@Article Valley allow John Doe abigail.ford@thesignage-inc.com");

        Assert.Equal(new[] { Denied }, Ask(handler, "John Doe", Request));
    }

    [Fact]
    public void Approval_can_be_removed_and_survives_a_restart()
    {
        var file = Path.GetTempFileName();
        File.Delete(file);
        Ask(Handler(grants: new Grants(file, () => _now)), "Awais",
            "@Article Valley allow @John Doe abigail.ford@thesignage-inc.com 2h");

        var restarted = Handler(grants: new Grants(file, () => _now));
        Assert.Equal(new[] { Ok }, Ask(restarted, "John Doe", Request));

        Ask(restarted, "Awais", "@Article Valley remove John Doe");
        Assert.Equal(new[] { Denied }, Ask(restarted, "John Doe", Request));
        File.Delete(file);
    }

    [Fact]
    public void Unreadable_code_is_reported() =>
        Assert.StartsWith("Could not get",
            Assert.Single(Ask(Handler(new FakeCodes { Result = null }), "Awais", Request)));

    [Fact]
    public void Each_new_message_is_answered_once_and_old_ones_never()
    {
        var chat = new FakeChat();
        chat.Messages.Add(new("old", "Awais", Request));
        var relay = new Relay(chat, Handler());

        relay.Poll();
        chat.Messages.Add(new("new", "Awais", Request));
        relay.Poll();
        relay.Poll();

        Assert.Single(chat.Sent);
    }

    [Fact]
    public void Custom_replies_and_the_first_reply_are_used()
    {
        var chat = new FakeChat();
        chat.Messages.Add(new("old", "Awais", "hello"));
        var replies = new Replies { First = "Hi {sender}, checking", Code = "{email}: {code} / {next}" };
        var relay = new Relay(chat, Handler(replies: replies));

        relay.Poll();
        chat.Messages.Add(new("new", "Awais", Request));
        relay.Poll();

        Assert.Equal(new[] { "Hi Awais, checking", "abigail.ford@thesignage-inc.com: 111222 / 333444" }, chat.Sent);
    }
}
