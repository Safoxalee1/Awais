using System.Text.Json;

namespace OtpRelay.Core;

public enum Role { User, Admin, SuperAdmin }

/// <summary>
/// One row of the access table. Admins get every code; a User gets only the listed emails.
/// </summary>
public record Person
{
    public string Name { get; init; } = "";
    public Role Role { get; init; } = Role.User;
    /// <summary>For example "Zoho". Empty means any platform.</summary>
    public string Platform { get; init; } = "";
    public string[] Emails { get; init; } = Array.Empty<string>();
}

/// <summary>One person's temporary access to one account.</summary>
public record Grant(string Name, string Email, DateTimeOffset Until);

/// <summary>Temporary approvals given by a Super Admin, kept in a file so they survive a restart.</summary>
public class Grants
{
    public static readonly TimeSpan Maximum = TimeSpan.FromHours(48);

    private readonly string? _path;
    private readonly Func<DateTimeOffset> _now;
    private readonly List<Grant> _grants = new();

    public Grants(string? path = null, Func<DateTimeOffset>? now = null)
    {
        _path = path;
        _now = now ?? (() => DateTimeOffset.Now);
        if (path is null || !File.Exists(path)) return;
        try { _grants.AddRange(JsonSerializer.Deserialize<List<Grant>>(File.ReadAllText(path))!); }
        catch (JsonException) { } // A damaged file means nobody has temporary access.
    }

    public DateTimeOffset Add(string name, string email, TimeSpan time)
    {
        lock (_grants)
        {
            var until = _now() + (time > Maximum ? Maximum : time);
            _grants.RemoveAll(g => Same(g.Name, name) && Same(g.Email, email));
            _grants.Add(new Grant(name.Trim(), email.Trim(), until));
            Save();
            return until;
        }
    }

    /// <summary>Removes every account the person was approved for.</summary>
    public bool Remove(string name)
    {
        lock (_grants)
        {
            var removed = _grants.RemoveAll(g => Same(g.Name, name)) > 0;
            if (removed) Save();
            return removed;
        }
    }

    public bool Has(string name, string email)
    {
        lock (_grants) return _grants.Any(g => Same(g.Name, name) && Same(g.Email, email) && _now() < g.Until);
    }

    public IReadOnlyList<Grant> Active()
    {
        lock (_grants) return _grants.Where(g => _now() < g.Until).ToList();
    }

    private static bool Same(string a, string b) => a.Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    private void Save()
    {
        _grants.RemoveAll(g => _now() >= g.Until);
        if (_path is not null) File.WriteAllText(_path, JsonSerializer.Serialize(_grants));
    }
}
