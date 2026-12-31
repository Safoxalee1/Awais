using OtpRelay.Core;
using Xunit;

public class RelayTests
{
    private class FakeCodes : ICodeSource
    {
        public int SecondsLeft = 20;
        private readonly string[] _accounts = { "leo@example.com", "leonard@example.com", "mia@example.com" };

        public IReadOnlyList<string> FindAccounts(string text) =>
            _accounts.Where(a => a.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

        public OtpCode? GetCode(string account) => new(account, "111222", SecondsLeft, "333444");
    }

    private class FakeChat : IChat
    {
        public List<ChatMessage> Messages = new();
        public List<string> Sent = new();
        public IReadOnlyList<ChatMessage> ReadMessages() => Messages.ToList();
        public void Send(string text) => Sent.Add(text);
    }

    private static string? Ask(string sender, string text, FakeCodes? codes = null) =>
        new RequestHandler(codes ?? new FakeCodes(), new[] { "Ali Khan" })
            .Handle(new ChatMessage("1", sender, text));

    [Theory]
    [InlineData("Someone Else")]
    [InlineData("~ Ali Khan")]
    [InlineData("Ali")]
    public void Unauthorized_senders_get_nothing(string sender) =>
        Assert.Null(Ask(sender, "otp mia"));

    [Theory]
    [InlineData("hello")]
    [InlineData("please send otp mia")]
    [InlineData("mia@example.com\nCode: 111222 (valid 20s)")]
    public void Other_messages_are_ignored(string text) => Assert.Null(Ask("Ali Khan", text));

    [Fact]
    public void Full_local_part_wins_over_partial_match() =>
        Assert.Equal("leo@example.com\nCode: 111222 (valid 20s)", Ask("ali khan", "OTP leo"));

    [Fact]
    public void Ambiguous_request_gets_no_code()
    {
        var reply = Ask("Ali Khan", "otp example")!;
        Assert.DoesNotContain("111222", reply);
    }

    [Fact]
    public void Next_code_is_added_when_the_current_one_is_about_to_expire() =>
        Assert.EndsWith("Next: 333444", Ask("Ali Khan", "otp mia", new FakeCodes { SecondsLeft = 4 }));

    [Fact]
    public void Each_new_message_is_answered_once_and_old_ones_never()
    {
        var chat = new FakeChat();
        chat.Messages.Add(new("old", "Ali Khan", "otp mia"));
        var relay = new Relay(chat, new RequestHandler(new FakeCodes(), new[] { "Ali Khan" }));

        relay.Poll();
        chat.Messages.Add(new("new", "Ali Khan", "otp mia"));
        relay.Poll();
        relay.Poll();

        Assert.Single(chat.Sent);
    }
}
