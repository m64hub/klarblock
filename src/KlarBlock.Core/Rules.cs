using System.Text.RegularExpressions;

namespace KlarBlock.Core;

/// <summary>
/// Regeln für Pausen, Kontingent, Wartezeiten und Deinstallation.
/// Reine Funktionen mit übergebener Uhrzeit, damit sie testbar sind.
/// </summary>
public static class Rules
{
    public const int DefaultCooldownHours = 24;
    public const int MinCooldownHours = 1;
    public const int MaxCooldownHours = 168;
    public const int DefaultWeeklyPauseMinutes = 120;
    public const int MaxWeeklyPauseMinutes = 300;
    public const int PauseDelayMinutes = 10;
    public static readonly int[] PauseLengths = { 15, 30, 60 };
    public const int MinReasons = 3;
    public const int MinReasonLength = 8;
    public const int MinAnswerLength = 15;

    // ------------------------------------------------------------------ Woche und Kontingent

    /// <summary>Montag 00:00 der Woche, in der <paramref name="now"/> liegt.</summary>
    public static DateTimeOffset WeekStart(DateTimeOffset now)
    {
        var daysSinceMonday = ((int)now.DayOfWeek + 6) % 7;
        var d = now.Date.AddDays(-daysSinceMonday);
        return new DateTimeOffset(d, now.Offset);
    }

    public static int UsedPauseMinutes(State s, DateTimeOffset now)
    {
        var start = WeekStart(now);
        double used = 0;
        foreach (var p in s.Pauses)
        {
            if (p.StartsAt < start) continue;
            // Geplante Pausen zählen voll; abgebrochene nur, soweit sie schon liefen.
            var end = p.CancelledAt is null ? p.PlannedEnd : p.EffectiveEnd;
            used += Math.Max(0, (end - p.StartsAt).TotalMinutes);
        }
        return (int)Math.Ceiling(used);
    }

    public static int RemainingPauseMinutes(State s, DateTimeOffset now) =>
        Math.Max(0, s.WeeklyPauseMinutes - UsedPauseMinutes(s, now));

    // ------------------------------------------------------------------ Pausen

    public static PauseRecord? CurrentOrPendingPause(State s, DateTimeOffset now) =>
        s.Pauses.LastOrDefault(p => p.CancelledAt is null && p.PlannedEnd > now);

    public static bool IsPaused(State s, DateTimeOffset now) =>
        s.Pauses.Any(p => p.StartsAt <= now && now < p.EffectiveEnd);

    /// <summary>Fehlermeldung oder null, wenn die Pause erlaubt ist.</summary>
    public static string? CheckPauseRequest(State s, int minutes, DateTimeOffset now)
    {
        if (!s.SetupDone) return "KlarBlock ist noch nicht eingerichtet.";
        if (!PauseLengths.Contains(minutes)) return "Diese Pausenlänge gibt es nicht.";
        if (CurrentOrPendingPause(s, now) is not null) return "Es läuft schon eine Pause oder ist angefordert.";
        var start = now.AddMinutes(PauseDelayMinutes);
        // Kontingent der Woche, in der die Pause beginnt
        var remaining = Math.Max(0, s.WeeklyPauseMinutes - UsedPauseMinutes(s, start));
        if (minutes > remaining)
            return remaining == 0
                ? "Dein Pausen-Kontingent für diese Woche ist aufgebraucht."
                : $"Du hast diese Woche nur noch {remaining} Minuten Pause übrig.";
        return null;
    }

    public static PauseRecord RequestPause(State s, int minutes, DateTimeOffset now)
    {
        var error = CheckPauseRequest(s, minutes, now);
        if (error is not null) throw new RuleException(error);
        var p = new PauseRecord { RequestedAt = now, StartsAt = now.AddMinutes(PauseDelayMinutes), Minutes = minutes };
        s.Pauses.Add(p);
        return p;
    }

    /// <summary>Bricht eine wartende oder laufende Pause ab. Abbrechen ist immer sofort erlaubt.</summary>
    public static bool CancelPause(State s, DateTimeOffset now)
    {
        var p = CurrentOrPendingPause(s, now);
        if (p is null) return false;
        p.CancelledAt = now;
        return true;
    }

    // ------------------------------------------------------------------ Einstellungen mit Wartezeit

    /// <summary>
    /// Strengere Einstellungen gelten sofort, lockerere erst nach der Wartezeit.
    /// Gibt true zurück, wenn die Änderung sofort angewendet wurde.
    /// </summary>
    public static bool RequestSettingChange(State s, ChangeKind kind, int value, DateTimeOffset now)
    {
        switch (kind)
        {
            case ChangeKind.WeeklyPauseMinutes:
                if (value < 0 || value > MaxWeeklyPauseMinutes)
                    throw new RuleException($"Das Kontingent muss zwischen 0 und {MaxWeeklyPauseMinutes} Minuten liegen.");
                s.PendingChanges.RemoveAll(c => c.Kind == kind);
                if (value <= s.WeeklyPauseMinutes) { s.WeeklyPauseMinutes = value; return true; }
                break;
            case ChangeKind.CooldownHours:
                if (value < MinCooldownHours || value > MaxCooldownHours)
                    throw new RuleException($"Die Wartezeit muss zwischen {MinCooldownHours} und {MaxCooldownHours} Stunden liegen.");
                s.PendingChanges.RemoveAll(c => c.Kind == kind);
                if (value >= s.CooldownHours) { s.CooldownHours = value; return true; }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        s.PendingChanges.Add(new PendingChange
        {
            Kind = kind, Value = value.ToString(), RequestedAt = now, EffectiveAt = now.AddHours(s.CooldownHours),
        });
        return false;
    }

    /// <summary>Eine Seite freigeben: wirkt erst nach der Wartezeit.</summary>
    public static PendingChange RequestAllowDomain(State s, string input, DateTimeOffset now)
    {
        var domain = Blocklist.NormalizeDomain(input) ?? throw new RuleException("Das ist keine gültige Domain.");
        if (domain.StartsWith("www.")) domain = domain[4..];
        if (Blocklist.BypassDomains.Contains(domain) || Blocklist.BypassDomains.Contains("www." + domain))
            throw new RuleException("Umgehungs-Seiten können nicht freigegeben werden.");
        if (s.Allowlist.Contains(domain)) throw new RuleException("Diese Seite ist schon freigegeben.");
        if (s.PendingChanges.Any(c => c.Kind == ChangeKind.AllowDomain && c.Value == domain))
            throw new RuleException("Diese Freigabe ist schon angefordert.");
        var change = new PendingChange
        {
            Kind = ChangeKind.AllowDomain, Value = domain, RequestedAt = now, EffectiveAt = now.AddHours(s.CooldownHours),
        };
        s.PendingChanges.Add(change);
        return change;
    }

    /// <summary>Freigabe zurücknehmen (strenger) gilt sofort.</summary>
    public static bool RemoveAllowDomain(State s, string domain) =>
        s.Allowlist.Remove(domain) | s.PendingChanges.RemoveAll(c => c.Kind == ChangeKind.AllowDomain && c.Value == domain) > 0;

    public static bool CancelPendingChange(State s, ChangeKind kind, string value) =>
        s.PendingChanges.RemoveAll(c => c.Kind == kind && c.Value == value) > 0;

    /// <summary>Wendet fällige Änderungen an. True, wenn sich die Sperrliste geändert hat.</summary>
    public static bool ApplyDueChanges(State s, DateTimeOffset now, out bool anyApplied)
    {
        var listChanged = false;
        anyApplied = false;
        foreach (var c in s.PendingChanges.Where(c => c.EffectiveAt <= now).ToList())
        {
            switch (c.Kind)
            {
                case ChangeKind.WeeklyPauseMinutes: s.WeeklyPauseMinutes = int.Parse(c.Value); break;
                case ChangeKind.CooldownHours: s.CooldownHours = int.Parse(c.Value); break;
                case ChangeKind.AllowDomain:
                    if (!s.Allowlist.Contains(c.Value)) s.Allowlist.Add(c.Value);
                    listChanged = true;
                    break;
            }
            s.PendingChanges.Remove(c);
            anyApplied = true;
        }
        return listChanged;
    }

    // ------------------------------------------------------------------ Deinstallation

    public static DateTimeOffset? UninstallReadyAt(State s) => s.UninstallRequestedAt?.AddHours(s.CooldownHours);

    public static bool CanConfirmUninstall(State s, DateTimeOffset now) =>
        UninstallReadyAt(s) is { } ready && now >= ready;

    public static void RequestUninstall(State s, DateTimeOffset now)
    {
        if (s.UninstallRequestedAt is null) s.UninstallRequestedAt = now;
    }

    public static void CancelUninstall(State s) => s.UninstallRequestedAt = null;

    // ------------------------------------------------------------------ Einrichtung und Texte

    public static string? CheckSetup(IReadOnlyList<string> reasons, int cooldownHours, int weeklyPauseMinutes)
    {
        if (reasons.Count < MinReasons) return $"Bitte schreib mindestens {MinReasons} Gründe, jeden in eine eigene Zeile.";
        if (reasons.Any(r => r.Trim().Length < MinReasonLength)) return "Schreib jeden Grund als ganzen Satz (mindestens 8 Zeichen).";
        if (cooldownHours < MinCooldownHours || cooldownHours > MaxCooldownHours) return "Ungültige Wartezeit.";
        if (weeklyPauseMinutes < 0 || weeklyPauseMinutes > MaxWeeklyPauseMinutes) return "Ungültiges Pausen-Kontingent.";
        return null;
    }

    public static string NormalizeText(string text) => Regex.Replace(text, @"\s+", " ").Trim().ToLowerInvariant();

    /// <summary>Abgetippter Grund muss bis auf Groß-/Kleinschreibung und Leerzeichen exakt stimmen.</summary>
    public static bool TypedMatches(string expected, string typed)
    {
        var e = NormalizeText(expected);
        return e.Length > 0 && e == NormalizeText(typed);
    }

    /// <summary>Freitext-Antworten brauchen mindestens 15 Zeichen. Schlüssel mit "_" (z. B. Skalen) sind ausgenommen.</summary>
    public static bool AnswersValid(IReadOnlyDictionary<string, string> answers) =>
        answers.Any(a => !a.Key.StartsWith('_')) &&
        answers.Where(a => !a.Key.StartsWith('_')).All(a => a.Value.Trim().Length >= MinAnswerLength);
}

public sealed class RuleException(string message) : Exception(message);
