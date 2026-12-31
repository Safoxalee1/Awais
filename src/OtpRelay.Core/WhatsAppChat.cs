using System.Text.Json;
using System.Text.Json.Nodes;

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

    public bool GroupIsOpen => (bool)_page.Evaluate(
        $"[...document.querySelectorAll('#main header span')].some(e => e.textContent === {Js(_group)})")!;

    public IReadOnlyList<ChatMessage> ReadMessages() =>
        GroupIsOpen
            ? _page.Evaluate(ReadScript).Deserialize<List<ChatMessage>>()!
            : Array.Empty<ChatMessage>();

    public void Reply(ChatMessage to, string text)
    {
        if (!GroupIsOpen) throw new InvalidOperationException("The group is no longer open.");

        // Right-click a corner of the message, away from links and mentions.
        Click("right", $$"""
            (() => {
              const row = [...document.querySelectorAll('#main [data-id]')].find(r => r.dataset.id === {{Js(to.Id)}});
              const el = row && row.querySelector('[data-pre-plain-text]');
              if (!el) return null;
              el.scrollIntoView({ block: 'center' });
              const box = el.getBoundingClientRect();
              return [box.right - 3, box.top + 3];
            })()
            """);
        Click("left", """
            (() => {
              const item = [...document.querySelectorAll('li, [role="button"], [role="menuitem"]')]
                .find(e => e.textContent.trim() === 'Reply' && e.getBoundingClientRect().width > 0);
              if (!item) return null;
              const box = item.getBoundingClientRect();
              return [box.left + box.width / 2, box.top + box.height / 2];
            })()
            """);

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

    private void Click(string button, string findPoint)
    {
        JsonNode? point = null;
        for (var attempt = 0; attempt < 10 && point is null; attempt++)
        {
            Thread.Sleep(200);
            point = _page.Evaluate(findPoint);
        }
        if (point is null) throw new InvalidOperationException("Could not find the message or its Reply menu.");

        foreach (var type in new[] { "mousePressed", "mouseReleased" })
            _page.Call("Input.dispatchMouseEvent", new JsonObject
            {
                ["type"] = type, ["button"] = button, ["clickCount"] = 1,
                ["x"] = (double)point[0]!, ["y"] = (double)point[1]!
            });
    }

    private static string Js(string value) => JsonSerializer.Serialize(value);
}
