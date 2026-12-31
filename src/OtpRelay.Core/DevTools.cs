using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OtpRelay.Core;

/// <summary>A small client for the browser debugging protocol of a WebView2 or Chromium page.</summary>
public sealed class DevTools : IDisposable
{
    private readonly ClientWebSocket _socket = new();
    private int _id;

    public static DevTools Connect(int port, string urlPart)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var list = JsonNode.Parse(http.GetStringAsync($"http://127.0.0.1:{port}/json/list").GetAwaiter().GetResult())!.AsArray();
        var pages = list.Where(p => (string?)p!["type"] == "page").ToList();
        var page = pages.FirstOrDefault(p =>
                ((string)p!["url"]!).Contains(urlPart, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"Port {port} is open, but no '{urlPart}' page. Pages: {string.Join(", ", pages.Select(p => (string?)p!["url"]))}");

        var client = new DevTools();
        client._socket.ConnectAsync(new Uri((string)page["webSocketDebuggerUrl"]!), Timeout()).GetAwaiter().GetResult();
        return client;
    }

    public bool IsOpen => _socket.State == WebSocketState.Open;

    /// <summary>Runs JavaScript in the page and returns its value.</summary>
    public JsonNode? Evaluate(string script)
    {
        var result = Call("Runtime.evaluate", new JsonObject { ["expression"] = script, ["returnByValue"] = true });
        if (result["exceptionDetails"] is { } error)
            throw new InvalidOperationException("Page script failed: " + error.ToJsonString());
        return result["result"]?["value"];
    }

    public JsonNode Call(string method, JsonObject parameters)
    {
        var id = ++_id;
        var request = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters };
        var cancel = Timeout();
        _socket.SendAsync(Encoding.UTF8.GetBytes(request.ToJsonString()), WebSocketMessageType.Text, true, cancel)
            .GetAwaiter().GetResult();

        var buffer = new byte[65536];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult part;
            do
            {
                part = _socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancel).GetAwaiter().GetResult();
                if (part.MessageType == WebSocketMessageType.Close)
                    throw new InvalidOperationException("WhatsApp closed the connection.");
                message.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);

            var reply = JsonNode.Parse(message.ToArray())!;
            if ((int?)reply["id"] != id) continue; // An event, not our answer.
            return reply["result"] ?? throw new InvalidOperationException(reply.ToJsonString());
        }
    }

    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token;

    public void Dispose() => _socket.Dispose();
}
