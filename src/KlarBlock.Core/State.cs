using System.Text.Json;
using System.Text.Json.Serialization;

namespace KlarBlock.Core;

/// <summary>Alles, was KlarBlock dauerhaft speichert. Wird nur vom Dienst geschrieben.</summary>
public sealed class State
{
    public int Version { get; set; } = 2;
    public bool SetupDone { get; set; }
    public List<string> Reasons { get; set; } = new();
    public string Letter { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; }

    /// <summary>Wartezeit vor Deinstallation, Freigaben und Lockerungen.</summary>
    public int CooldownMinutes { get; set; } = Rules.DefaultCooldownMinutes;

    /// <summary>Pausen-Kontingent pro Woche (Montag bis Sonntag).</summary>
    public int WeeklyPauseMinutes { get; set; } = Rules.DefaultWeeklyPauseMinutes;

    public List<PauseRecord> Pauses { get; set; } = new();
    public List<PendingChange> PendingChanges { get; set; } = new();
    public List<string> Allowlist { get; set; } = new();

    public DateTimeOffset? UninstallRequestedAt { get; set; }
    public bool UninstallConfirmed { get; set; }

    /// <summary>Formular-Antworten (Pausen, Deinstallation, Freigaben) zum späteren Nachlesen.</summary>
    public List<JournalEntry> Journal { get; set; } = new();

    public DateTimeOffset? ListsUpdatedAt { get; set; }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static State Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<State>(File.ReadAllText(path), Json) ?? new State();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new State();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}

public sealed class PauseRecord
{
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public int Minutes { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }

    [JsonIgnore] public DateTimeOffset PlannedEnd => StartsAt.AddMinutes(Minutes);

    /// <summary>Tatsächliches Ende: geplantes Ende oder früherer Abbruch.</summary>
    [JsonIgnore]
    public DateTimeOffset EffectiveEnd =>
        CancelledAt is { } c && c < PlannedEnd ? (c < StartsAt ? StartsAt : c) : PlannedEnd;
}

public enum ChangeKind { WeeklyPauseMinutes, CooldownMinutes, AllowDomain }

public sealed class PendingChange
{
    public ChangeKind Kind { get; set; }
    public string Value { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset EffectiveAt { get; set; }
}

public sealed class JournalEntry
{
    public DateTimeOffset At { get; set; }
    public string Kind { get; set; } = "";
    public Dictionary<string, string> Answers { get; set; } = new();
}
