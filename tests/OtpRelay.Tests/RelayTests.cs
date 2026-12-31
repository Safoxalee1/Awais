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

    private static RequestHandler Handler(FakeCodes? codes = null) =>
        new(codes ?? new FakeCodes(), "Article Valley", new[] { "Awais" });

    [Theory]
    [InlineData(Request)]
    [InlineData("@\u2068Article Valley\u2069 Zoho abigail.ford@thesignage-inc.com")]
    public void Authorized_request_gets_current_and_next_code(string text) =>
        Assert.Equal(
            "now code 111222 next is 333444",
            Handler().Handle(new("1", "Awais", text)));

    [Theory]
    [InlineData("Someone Else")]
    [InlineData("~ Awais")]
    [InlineData("Awais Khan")]
    public void Unauthorized_senders_get_nothing(string sender) =>
        Assert.Null(Handler().Handle(new("1", sender, Request)));

    [Theory]
    [InlineData("Zoho abigail.ford@thesignage-inc.com")]
    [InlineData("@Article Valleys Zoho abigail.ford@thesignage-inc.com")]
    [InlineData("@Article Valley Zoho abigail")]
    [InlineData("@Article Valley please send Zoho abigail.ford@thesignage-inc.com")]
    public void Other_messages_are_ignored(string text) =>
        Assert.Null(Handler().Handle(new("1", "Awais", text)));

    [Fact]
    public void Unreadable_code_is_reported() =>
        Assert.StartsWith("Could not get",
            Handler(new FakeCodes { Result = null }).Handle(new("1", "Awais", Request)));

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
}
