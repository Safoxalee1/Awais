using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OtpRelay.Core;

/// <summary>Reads and answers one group through the page inside WhatsApp Desktop.</summary>
public class WhatsAppChat : IChat
{
    private readonly DevTools _page;
    private readonly string _group;

    public WhatsAppChat(DevTools page, string group)
    {
        _page = page;
        _group = group;
    }

    // Replies quote other people's text, so they are never treated as requests.
    private const string ReadScript = """
        [...document.querySelectorAll('#main [data-pre-plain-text]')].flatMap(el => {
          const row = el.closest('[data-id]');
          if (!row || row.dataset.id.startsWith('true_') || el.closest('.message-out')) return [];
          if (row.querySelector('[data-testid="quoted-message"], [aria-label="Quoted message"], .quoted-mention')) return [];
          const sender = el.dataset.prePlainText.replace(/^\[[^\]]*\]\s*/, '').replace(/:\s*$/, '');
          return [{ Id: row.dataset.id, Sender: sender, Text: el.innerText }];
        })
        """;

    public Action<string>? Log { get; init; }

    public bool GroupIsOpen => (bool)_page.Evaluate(
        $"[...document.querySelectorAll('#main header span')].some(e => e.textContent === {Js(_group)})")!;

    public IReadOnlyList<ChatMessage> ReadMessages() =>
        GroupIsOpen
            ? _page.Evaluate(ReadScript).Deserialize<List<ChatMessage>>()!
            : Array.Empty<ChatMessage>();

    public void Reply(ChatMessage to, string text)
    {
        if (!GroupIsOpen) throw new InvalidOperationException("The group is no longer open.");

        if (!Quote(to))
        {
            // A code without a quote is better than no code; name the account instead.
            var account = Regex.Match(to.Text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+").Value;
            if (account.Length > 0) text = $"{account} {text}";
            Log?.Invoke("Could not open the Reply menu, so the answer is sent without a quote.");
        }

        // Anything already typed in the box is replaced.
        var ready = (bool)_page.Evaluate("""
            (() => {
              const box = document.querySelector('#main footer [contenteditable="true"]');
              if (!box) return false;
              box.focus();
              document.execCommand('selectAll');
              return true;
            })()
            """)!;
        if (!ready) throw new InvalidOperationException("The message box was not found.");

        _page.Call("Input.insertText", new JsonObject { ["text"] = text });
        Thread.Sleep(300);
        if (!GroupIsOpen) throw new InvalidOperationException("The group is no longer open.");
        foreach (var type in new[] { "keyDown", "keyUp" })
            _page.Call("Input.dispatchKeyEvent", new JsonObject
            {
                ["type"] = type, ["key"] = "Enter", ["code"] = "Enter",
                ["windowsVirtualKeyCode"] = 13, ["text"] = type == "keyDown" ? "\r" : ""
            });
    }

    /// <summary>Right-clicks the message and chooses Reply.</summary>
    private bool Quote(ChatMessage to)
    {
        // Right-click a corner of the message, away from links and mentions.
        var clicked = Click("right", $$"""
            (() => {
              const row = [...document.querySelectorAll('#main [data-id]')].find(r => r.dataset.id === {{Js(to.Id)}});
              const el = row && row.querySelector('[data-pre-plain-text]');
              if (!el) return null;
              el.scrollIntoView({ block: 'center' });
              const box = el.getBoundingClientRect();
              return [box.right - 3, box.top + 3];
            })()
            """);

        // Icons carry hidden text, so look for the visible label itself, outside the messages.
        return clicked && Click("left", """
            (() => {
              const label = [...document.querySelectorAll('body *')].reverse().find(e =>
                !(e instanceof SVGElement) && !e.closest('[data-id]') &&
                e.innerText?.trim() === 'Reply' && e.getBoundingClientRect().width > 0);
              if (!label) return null;
              const box = label.getBoundingClientRect();
              return [box.left + box.width / 2, box.top + box.height / 2];
            })()
            """);
    }

    private bool Click(string button, string findPoint)
    {
        JsonNode? point = null;
        for (var attempt = 0; attempt < 10 && point is null; attempt++)
        {
            Thread.Sleep(200);
            point = _page.Evaluate(findPoint);
        }
        if (point is null) return false;

        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            _page.Call("Input.dispatchMouseEvent", new JsonObject
            {
                ["type"] = type, ["button"] = type == "mouseMoved" ? "none" : button, ["clickCount"] = 1,
                ["x"] = (double)point[0]!, ["y"] = (double)point[1]!
            });
        return true;
    }

    private static string Js(string value) => JsonSerializer.Serialize(value);
}
