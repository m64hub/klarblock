using System.Text.RegularExpressions;

namespace KlarBlock.Core;

/// <summary>
/// Regeln für Wartezeiten, Freigaben und Deinstallation.
/// Reine Funktionen mit übergebener Uhrzeit, damit sie testbar sind.
/// </summary>
public static class Rules
{
    public const int DefaultCooldownMinutes = 24 * 60;
    public const int MinCooldownMinutes = 10;
    public const int MaxCooldownMinutes = 7 * 24 * 60;

    /// <summary>Auswahl für die Wartezeit in der App (Minuten).</summary>
    public static readonly int[] CooldownChoices = { 10, 30, 60, 3 * 60, 6 * 60, 12 * 60, 24 * 60, 48 * 60, 72 * 60, 7 * 24 * 60 };
    public const int MinReasons = 3;
    public const int MinReasonLength = 8;
    public const int MinAnswerLength = 15;

    /// <summary>Montag 00:00 der Woche, in der <paramref name="now"/> liegt (für die Versuchs-Statistik).</summary>
    public static DateTimeOffset WeekStart(DateTimeOffset now)
    {
        var daysSinceMonday = ((int)now.DayOfWeek + 6) % 7;
        var d = now.Date.AddDays(-daysSinceMonday);
        return new DateTimeOffset(d, now.Offset);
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
            case ChangeKind.CooldownMinutes:
                if (value < MinCooldownMinutes || value > MaxCooldownMinutes)
                    throw new RuleException($"Die Wartezeit muss zwischen {FormatDuration(MinCooldownMinutes)} und {FormatDuration(MaxCooldownMinutes)} liegen.");
                s.PendingChanges.RemoveAll(c => c.Kind == kind);
                if (value >= s.CooldownMinutes) { s.CooldownMinutes = value; return true; }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        s.PendingChanges.Add(new PendingChange
        {
            Kind = kind, Value = value.ToString(), RequestedAt = now, EffectiveAt = now.AddMinutes(s.CooldownMinutes),
        });
        return false;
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
                case ChangeKind.CooldownMinutes: s.CooldownMinutes = int.Parse(c.Value); break;
                case ChangeKind.AllowDomain: // nur noch alte Anfragen aus Version 2.0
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

    public static DateTimeOffset? UninstallReadyAt(State s) => s.UninstallRequestedAt?.AddMinutes(s.CooldownMinutes);

    public static bool CanConfirmUninstall(State s, DateTimeOffset now) =>
        UninstallReadyAt(s) is { } ready && now >= ready;

    public static void RequestUninstall(State s, DateTimeOffset now)
    {
        if (s.UninstallRequestedAt is null) s.UninstallRequestedAt = now;
    }

    public static void CancelUninstall(State s) => s.UninstallRequestedAt = null;

    // ------------------------------------------------------------------ Einrichtung und Texte

    public static string? CheckSetup(IReadOnlyList<string> reasons, int cooldownMinutes)
    {
        if (reasons.Count < MinReasons) return $"Bitte schreib mindestens {MinReasons} Gründe, jeden in eine eigene Zeile.";
        if (reasons.Any(r => r.Trim().Length < MinReasonLength)) return "Schreib jeden Grund als ganzen Satz (mindestens 8 Zeichen).";
        if (cooldownMinutes < MinCooldownMinutes || cooldownMinutes > MaxCooldownMinutes) return "Ungültige Wartezeit.";
        return null;
    }

    public static string FormatDuration(int minutes) => minutes switch
    {
        < 60 => $"{minutes} Minuten",
        60 => "1 Stunde",
        _ when minutes % (24 * 60) == 0 && minutes >= 48 * 60 => $"{minutes / (24 * 60)} Tage",
        _ when minutes % 60 == 0 => $"{minutes / 60} Stunden",
        _ => $"{minutes / 60} Std. {minutes % 60} Min.",
    };

    /// <summary>Für den Vergleich: Kleinschreibung, Umlaute ausgeschrieben, ohne Satzzeichen, einfache Leerzeichen.</summary>
    public static string NormalizeText(string text)
    {
        var t = text.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        t = Regex.Replace(t, @"[^\p{L}\p{N}\s]", "");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>
    /// Abgetippter Grund: Groß-/Kleinschreibung, Satzzeichen und Umlaute egal,
    /// dazu ein paar Tippfehler erlaubt (etwa 1 pro 10 Zeichen, mindestens 2).
    /// Der Grund wird beim Abtippen immer angezeigt, man muss ihn also nicht auswendig wissen.
    /// </summary>
    public static bool TypedMatches(string expected, string typed)
    {
        var e = NormalizeText(expected);
        var t = NormalizeText(typed);
        if (e.Length == 0 || t.Length == 0) return false;
        var allowed = Math.Max(2, e.Length / 10);
        return Math.Abs(e.Length - t.Length) <= allowed && Levenshtein(e, t) <= allowed;
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Freitext-Antworten brauchen mindestens 15 Zeichen. Schlüssel mit "_" (z. B. Skalen) sind ausgenommen.</summary>
    public static bool AnswersValid(IReadOnlyDictionary<string, string> answers) =>
        answers.Any(a => !a.Key.StartsWith('_')) &&
        answers.Where(a => !a.Key.StartsWith('_')).All(a => a.Value.Trim().Length >= MinAnswerLength);
}

public sealed class RuleException(string message) : Exception(message);
