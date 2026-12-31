using System.Text.Json;
using OtpRelay.Core;

namespace OtpRelay.App;

public record Settings
{
    public int Seconds { get; init; } = 5;
    public string Group { get; init; } = "Awais OTP helper";
    public string BotName { get; init; } = "Article Valley";
    public Person[] People { get; init; } = Array.Empty<Person>();
    /// <summary>The plain name list of versions up to 0.3, turned into People when loaded.</summary>
    public string[]? Authorized { get; init; }
    public Replies Replies { get; init; } = new();

    private static readonly string Folder = AppContext.BaseDirectory;
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        var settings = Read();
        if (settings.People.Length > 0 || settings.Authorized is null) return settings;

        // Everyone listed before could get every code. Awais becomes Super Admin.
        var people = settings.Authorized.Where(n => n.Trim().Length > 0).Select(n => new Person
        {
            Name = n.Trim(),
            Role = n.Trim().Equals("Awais", StringComparison.OrdinalIgnoreCase) ? Role.SuperAdmin : Role.Admin
        });
        return settings with { People = people.ToArray(), Authorized = null };
    }

    public static Grants LoadGrants() => new(Path.Combine(Folder, "grants.json"));

    private static Settings Read()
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
