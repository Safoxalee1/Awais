namespace OtpRelay.Core;

/// <summary>A group message. Id must stay the same each time the message is read.</summary>
public record ChatMessage(string Id, string Sender, string Text);

public record OtpCode(string Account, string Code, int SecondsLeft, string? NextCode);

public interface ICodeSource
{
    /// <summary>Accounts (email addresses) that contain the text.</summary>
    IReadOnlyList<string> FindAccounts(string text);
    OtpCode? GetCode(string account);
}

public interface IChat
{
    /// <summary>Messages currently visible in the group, oldest first.</summary>
    IReadOnlyList<ChatMessage> ReadMessages();
    void Send(string text);
}
