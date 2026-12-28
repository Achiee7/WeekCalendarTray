using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using WeekCalendarTray.Core;

namespace WeekCalendarTray;

internal enum Service { Google, Microsoft }
internal enum ChangeKind { Create, Update, Delete, Accept, Tentative, Decline }
internal enum Delivery { Pending, Sending, Conflict, Uncertain, Failed }
internal enum Repeat { None, Daily, Weekly, Monthly, Yearly, Custom }

internal sealed record Appointment
{
    public string Id { get; init; } = "";
    public string? Series { get; init; }
    public string? Revision { get; init; }
    public string Title { get; init; } = "";
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset End { get; init; }
    public bool AllDay { get; init; }
    public string? Place { get; init; }
    public string? Description { get; init; }
    public string? Link { get; init; }
    public string? Join { get; init; }
    public string? Organizer { get; init; }
    public string? Reply { get; init; }
    public string? Self { get; init; }
    public bool Own { get; init; } = true;
    public bool ReadOnly { get; init; }
    public string[] Guests { get; init; } = [];
    public int? Reminder { get; init; }
    public Repeat Repeats { get; init; }
    public int? Count { get; init; }
    public bool Online { get; init; }
    public bool HiddenGuests { get; init; }
    public bool HasPeople => HiddenGuests || Guests.Length > 0 || !Own;
}

internal sealed record Change(ChangeKind Kind, Appointment Item, Appointment? Original, bool Confirmed)
{
    public string Key { get; init; } = Guid.NewGuid().ToString("N");
    public Delivery Status { get; init; }
}

internal sealed record RemoteCalendar(string Id, string Name, bool Writable, bool Primary, bool Meetings)
{
    public string Key { get; init; } = "cloud-" + Guid.NewGuid().ToString("N");
    internal bool Pending(string id, string? series = null) =>
        Changes.Any(x => x.Item.Id == id || x.Item.Series == id || x.Item.Id == series);
    public bool Selected { get; init; }
    public string? Color { get; init; }
    public string? Cursor { get; init; }
    public DateOnly Anchor { get; init; }
    public DateTimeOffset? LastSync { get; init; }
    public Appointment[] Events { get; init; } = [];
    public Change[] Changes { get; init; } = [];
    public bool Available { get; init; } = true;
}

internal sealed record ConnectedAccount(Service Provider, string Subject, string Label, byte[] Credential)
{
    public string Key { get; init; } = Guid.NewGuid().ToString("N");
    public RemoteCalendar[] Calendars { get; init; } = [];
    public DateTimeOffset? RetryAfter { get; init; }
    public DateTimeOffset? LastDiscovery { get; init; }
    public bool Throttled { get; init; }
    public int Failures { get; init; }
    public bool Reconnect { get; init; }
}

internal sealed record CloudState
{
    public ConnectedAccount[] Accounts { get; init; } = [];
    public string? DefaultCalendar { get; init; }

    internal IEnumerable<(ConnectedAccount Account, RemoteCalendar Calendar)> Sources =>
        Accounts.SelectMany(a => a.Calendars.Select(c => (a, c)));

    internal CloudState Replace(ConnectedAccount account) => this with
    {
        Accounts = Accounts.Select(a => a.Key == account.Key ? account : a).ToArray()
    };

    internal CloudState Replace(RemoteCalendar calendar) => this with
    {
        Accounts = Accounts.Select(a => a with
        {
            Calendars = a.Calendars.Select(c => c.Key == calendar.Key ? calendar : c).ToArray()
        }).ToArray()
    };

    internal IEnumerable<CalendarEvent> Project()
    {
        foreach (var (_, c) in Sources.Where(x => x.Calendar.Selected && x.Calendar.Available))
        {
            var pending = c.Changes.ToDictionary(x => x.Item.Id);
            foreach (var e in c.Events)
            {
                if (pending.ContainsKey(e.Id)) continue;
                yield return Convert(e, null);
            }
            foreach (var change in c.Changes)
                yield return Convert(change.Item, $"{change.Kind} · {change.Status}");

            CalendarEvent Convert(Appointment a, string? status) => new(c.Key, c.Name, a.Id,
                string.IsNullOrEmpty(a.Title) ? "(No title)" : a.Title, a.Start, a.End, a.AllDay,
                a.Place, a.Description, a.Organizer, a.Link)
            {
                Revision = a.Revision, MeetingLink = a.Join, SyncStatus = status, Color = c.Color
            };
        }
    }
}

// One user-bound, atomically replaced snapshot. Pending changes and cursors
// are committed together. Never silently reset a damaged outbox.
internal sealed class CloudVault(string path)
{
    internal static string DefaultPath => Path.Combine(AppPaths.TestDataDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WeekCalendarTray"),
        "accounts.v1.dpapi");

    internal async Task<CloudState> LoadAsync()
    {
        byte[] cipher;
        try { cipher = await File.ReadAllBytesAsync(path).ConfigureAwait(false); }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        var plain = ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<CloudState>(plain) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal async Task SaveAsync(CloudState state)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(state);
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                16384, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(encrypted).ConfigureAwait(false);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
