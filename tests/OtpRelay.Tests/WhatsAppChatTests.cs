using System.Diagnostics;
using OtpRelay.Core;
using Xunit;

/// <summary>
/// Runs against a mock page in a real Chromium. The mock follows WhatsApp Web's markup as we
/// understand it, so passing does not prove that the real app matches. Skipped without CHROMIUM.
/// </summary>
public class WhatsAppChatTests
{
    private const string Mock = """
        <div id="main"><header><span>Awais OTP helper</span></header>
        <div data-id="false_1"><div data-pre-plain-text="[3:13 pm, 31/12/2026] Awais: " style="width:300px">
          <span>@Article Valley<br>Zoho<br><a>Abigail.ford@thesignage-inc.com</a></span></div></div>
        <div data-id="true_2"><div data-pre-plain-text="[3:14 pm, 31/12/2026] Article Valley: ">mine</div></div>
        <div data-id="false_3"><div data-testid="quoted-message">q</div>
          <div data-pre-plain-text="[3:15 pm, 31/12/2026] Awais: ">a reply</div></div>
        <footer><div contenteditable="true">half typed</div></footer></div>
        <script>
          window.sent = [];
          document.addEventListener('contextmenu', e => {
            e.preventDefault();
            const li = document.createElement('li'); li.innerHTML = '<svg width="16" height="16"><title>ic-reply</title></svg><span>Reply</span>';
            li.onclick = () => { window.quoting = true; li.remove(); };
            document.body.appendChild(li);
          });
          const box = document.querySelector('[contenteditable]');
          box.addEventListener('keydown', e => {
            if (e.key === 'Enter') { e.preventDefault(); window.sent.push([window.quoting, box.innerText]); }
          });
        </script>
        """;

    [Fact]
    public void Reads_requests_and_sends_a_quoted_reply()
    {
        var browser = Environment.GetEnvironmentVariable("CHROMIUM");
        if (browser is null) return;

        var folder = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(folder, "mock.html");
        File.WriteAllText(file, Mock);
        using var process = Process.Start(new ProcessStartInfo(browser,
            $"--headless --no-sandbox --remote-debugging-port=9333 --user-data-dir={folder} file://{file}")
            { RedirectStandardError = true })!;
        try
        {
            DevTools? page = null;
            for (var i = 0; i < 50 && page is null; i++)
            {
                Thread.Sleep(200);
                try { page = DevTools.Connect(9333, "mock.html"); } catch (Exception) { }
            }
            Thread.Sleep(500);
            var chat = new WhatsAppChat(page!, "Awais OTP helper");

            var message = Assert.Single(chat.ReadMessages());
            Assert.Equal("Awais", message.Sender);
            Assert.Equal("abigail.ford@thesignage-inc.com", RequestParser.Parse(message.Text, "Article Valley")!.Email);

            chat.Reply(message, "now code 111222");
            Assert.Equal("[[true,\"now code 111222\"]]", page!.Evaluate("window.sent")!.ToJsonString());

            Assert.Empty(new WhatsAppChat(page, "Another group").ReadMessages());
        }
        finally { process.Kill(true); }
    }
}
