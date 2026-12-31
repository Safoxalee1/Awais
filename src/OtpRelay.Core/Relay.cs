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

    /// <summary>One check of the group. The first messages found are only recorded.</summary>
    public void Poll()
    {
        var messages = _chat.ReadMessages();
        if (messages.Count == 0) return;

        // Only what follows the last known message is new. Older history that gets
        // loaded by scrolling up must never be answered.
        var lastKnown = -1;
        for (var i = 0; i < messages.Count; i++)
            if (_seen.Contains(messages[i].Id)) lastKnown = i;
        var answer = _started && (lastKnown >= 0 || _seen.Count == 0);

        for (var i = 0; i < messages.Count; i++)
        {
            // Marked as seen before replying, so a failed send never repeats a code.
            if (!_seen.Add(messages[i].Id) || !answer || i < lastKnown) continue;

            var reply = _handler.Handle(messages[i]);
            if (reply is not null) _chat.Reply(messages[i], reply);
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
