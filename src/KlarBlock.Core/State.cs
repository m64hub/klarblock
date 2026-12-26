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

    // Pausen gibt es seit 2.1 nicht mehr. Alte Felder (weeklyPauseMinutes, pauses) in state.json werden
    // beim Laden ignoriert, eine laufende Pause endet also mit dem Update.
    public List<PendingChange> PendingChanges { get; set; } = new();
    public List<string> Allowlist { get; set; } = new();

    public DateTimeOffset? UninstallRequestedAt { get; set; }
    public bool UninstallConfirmed { get; set; }

    /// <summary>Formular-Antworten (Deinstallation, Lockerungen) und Freigaben zum späteren Nachlesen.</summary>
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
            var s = JsonSerializer.Deserialize<State>(File.ReadAllText(path), Json) ?? new State();
            // Alte Anfragen für das Pausen-Kontingent (früher Wert 0) verwerfen.
            s.PendingChanges.RemoveAll(c => !Enum.IsDefined(c.Kind));
            return s;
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

/// <summary>Feste Zahlen, weil state.json sie als Zahl speichert (0 war früher das Pausen-Kontingent).</summary>
public enum ChangeKind { CooldownMinutes = 1, AllowDomain = 2 }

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
