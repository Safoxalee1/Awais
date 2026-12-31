namespace OtpRelay.Core;

/// <summary>A group message. Id must stay the same each time the message is read.</summary>
public record ChatMessage(string Id, string Sender, string Text);

public record OtpRequest(string Platform, string Email);

/// <summary>"allow Name [email] [24h]" or "remove Name".</summary>
public record AccessCommand(bool Allow, string Name, TimeSpan Time, string? Email = null);

public record OtpCode(string Code, int SecondsLeft, string? NextCode);

public interface ICodeSource
{
    /// <summary>The code for exactly this account, or null if it cannot be read safely.</summary>
    OtpCode? GetCode(OtpRequest request);
}

public interface IChat
{
    /// <summary>Messages from others now loaded in the group, oldest first. Empty if the group is not open.</summary>
    IReadOnlyList<ChatMessage> ReadMessages();
    /// <summary>Sends the text as a quoted reply to the message.</summary>
    void Reply(ChatMessage to, string text);
}
