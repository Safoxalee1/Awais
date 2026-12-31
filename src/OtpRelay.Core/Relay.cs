namespace OtpRelay.Core;

public class Relay
{
    private readonly IChat _chat;
    private readonly RequestHandler _handler;
    private readonly HashSet<string> _seen = new();
    private bool _started;

    public Relay(IChat chat, RequestHandler handler)
    {
        _chat = chat;
        _handler = handler;
    }

    /// <summary>One check of the group. The first one only records the old messages.</summary>
    public void Poll()
    {
        foreach (var message in _chat.ReadMessages())
        {
            // Marked as seen before replying, so a failed send never repeats a code.
            if (!_seen.Add(message.Id) || !_started) continue;

            var reply = _handler.Handle(message);
            if (reply is not null) _chat.Reply(message, reply);
        }
        _started = true;
    }

    public async Task RunAsync(TimeSpan interval, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(interval);
        do Poll();
        while (await timer.WaitForNextTickAsync(stop));
    }
}
