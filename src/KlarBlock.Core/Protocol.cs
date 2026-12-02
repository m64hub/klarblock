using System.Text.Json;
using System.Text.Json.Serialization;

namespace KlarBlock.Core;

/// <summary>
/// Nachrichten zwischen App (Benutzer) und Dienst (System) über Named Pipes, eine JSON-Zeile pro Nachricht.
/// Nur der Dienst ändert Einstellungen und die Hosts-Datei.
/// </summary>
public static class Protocol
{
    public const string ControlPipe = "KlarBlock.Control";
    public const string EventPipe = "KlarBlock.Events";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    public static T? Deserialize<T>(string line) => JsonSerializer.Deserialize<T>(line, Json);
}

public enum Command
{
    Status,
    Setup,
    RequestPause,
    CancelPause,
    RequestUninstall,
    CancelUninstall,
    ConfirmUninstall,
    ChangeSetting,
    CancelSettingChange,
    RequestAllowDomain,
    RemoveAllowDomain,
    UpdateLists,
}

public sealed class Request
{
    public Command Command { get; set; }
    public List<string>? Reasons { get; set; }
    public string? Letter { get; set; }
    public int? CooldownMinutes { get; set; }
    public int? WeeklyPauseMinutes { get; set; }
    public int? Minutes { get; set; }
    public ChangeKind? Kind { get; set; }
    public int? Value { get; set; }
    public string? Domain { get; set; }
    public Dictionary<string, string>? Answers { get; set; }
}

public sealed class Response
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Message { get; set; }
    public StatusInfo? Status { get; set; }

    public static Response Fail(string error) => new() { Ok = false, Error = error };
}

public sealed class StatusInfo
{
    public bool SetupDone { get; set; }
    public List<string> Reasons { get; set; } = new();
    public string Letter { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; }
    public int DaysActive { get; set; }
    public int AttemptsToday { get; set; }
    public int AttemptsThisWeek { get; set; }
    public int CooldownMinutes { get; set; }
    public int WeeklyPauseMinutes { get; set; }
    public int RemainingPauseMinutes { get; set; }
    public bool Paused { get; set; }
    public DateTimeOffset? PauseStartsAt { get; set; }
    public DateTimeOffset? PauseEndsAt { get; set; }
    public DateTimeOffset? UninstallRequestedAt { get; set; }
    public DateTimeOffset? UninstallReadyAt { get; set; }
    public bool UninstallConfirmed { get; set; }
    public List<PendingChange> PendingChanges { get; set; } = new();
    public List<string> Allowlist { get; set; } = new();
    public int DomainCount { get; set; }
    public DateTimeOffset? ListsUpdatedAt { get; set; }
    public bool HostsOk { get; set; }
}

public sealed class BlockedEvent
{
    public string What { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public int AttemptsToday { get; set; }
}
