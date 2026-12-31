using System.Text.Json;
using OtpRelay.Core;

namespace OtpRelay.App;

public record Settings
{
    public int Seconds { get; init; } = 5;
    public string Group { get; init; } = "Awais OTP helper";
    public string BotName { get; init; } = "Article Valley";
    public string[] Authorized { get; init; } = Array.Empty<string>();
    public Replies Replies { get; init; } = new();

    private static readonly string Folder = AppContext.BaseDirectory;
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        if (File.Exists(FilePath))
        {
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
            catch (JsonException) { return new(); }
        }
        // Names saved by the first test build.
        var old = Path.Combine(Folder, "authorized.txt");
        return File.Exists(old) ? new() { Authorized = File.ReadAllLines(old) } : new();
    }

    public void Save() =>
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}
