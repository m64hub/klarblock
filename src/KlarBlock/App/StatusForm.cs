using System.Diagnostics;
using KlarBlock.Core;

namespace KlarBlock.App;

/// <summary>Statusfenster: Fortschritt, Pause, Freigaben, Einstellungen, Deinstallation.</summary>
internal sealed class StatusForm : Form
{
    private readonly FlowLayoutPanel _col;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 5000 };
    private StatusInfo? _status;

    public StatusForm()
    {
        Ui.Style(this, "KlarBlock");
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _col = Ui.Column(new Padding(28, 20, 28, 20));
        Controls.Add(_col);
        _refresh.Tick += (_, _) => Reload();
        Shown += (_, _) => { Reload(); _refresh.Start(); };
        FormClosed += (_, _) => _refresh.Dispose();
    }

    private void Reload()
    {
        var r = ServiceClient.Send(new Request { Command = Command.Status });
        _status = r.Status;
        _col.SuspendLayout();
        _col.Controls.Clear();
        if (_status is null)
        {
            _col.Controls.Add(Ui.Label(r.Error ?? "Keine Verbindung zum Dienst.", color: Ui.Accent));
        }
        else
        {
            Build(_status);
        }
        _col.ResumeLayout();
    }

    private void Build(StatusInfo s)
    {
        var now = DateTimeOffset.Now;
        if (s.UninstallConfirmed)
        {
            _col.Controls.Add(Ui.Label("KlarBlock ist deaktiviert", 20, FontStyle.Bold));
            _col.Controls.Add(Ui.Button("Deinstallation starten", (_, _) => LaunchUninstaller(), primary: true));
            return;
        }

        _col.Controls.Add(Ui.Label(s.Paused ? "Pause läuft" : "KlarBlock ist aktiv", 20, FontStyle.Bold,
            s.Paused ? Ui.Accent : Ui.Ok));
        _col.Controls.Add(Ui.Label(
            $"Seit {s.DaysActive} Tagen aktiv · Versuche heute: {s.AttemptsToday} · diese Woche: {s.AttemptsThisWeek}",
            color: Ui.Muted));
        _col.Controls.Add(Ui.Label($"{s.DomainCount:N0} gesperrte Domains" +
            (s.ListsUpdatedAt is null ? "" : $", Listen vom {s.ListsUpdatedAt.Value.ToLocalTime():dd.MM.yyyy}"), color: Ui.Muted));
        if (!s.HostsOk) _col.Controls.Add(Ui.Label("Die Sperre wird gerade repariert.", color: Ui.Accent));

        // --- Pause
        _col.Controls.Add(Ui.Label("Pause", 13, FontStyle.Bold));
        if (s.PauseStartsAt is { } start && s.PauseEndsAt is { } end)
        {
            _col.Controls.Add(Ui.Label(start > now
                ? $"Pause beginnt {Ui.Time(start)} und endet {Ui.Time(end)}."
                : $"Pause läuft bis {Ui.Time(end)}."));
            AddRow(Ui.Button("Pause beenden", (_, _) => Do(new Request { Command = Command.CancelPause })));
        }
        else
        {
            _col.Controls.Add(Ui.Label($"Noch {s.RemainingPauseMinutes} von {s.WeeklyPauseMinutes} Minuten diese Woche. " +
                                       $"Eine Pause beginnt {Rules.PauseDelayMinutes} Minuten nach der Anfrage."));
            if (s.RemainingPauseMinutes >= Rules.PauseLengths.Min())
                AddRow(Ui.Button("Pause anfordern …", (_, _) => RequestPause()));
        }

        // --- Freigaben und Einstellungen
        _col.Controls.Add(Ui.Label("Freigaben und Einstellungen", 13, FontStyle.Bold));
        _col.Controls.Add(Ui.Label($"Wartezeit: {Rules.FormatDuration(s.CooldownMinutes)} · Pausen-Kontingent: {s.WeeklyPauseMinutes} Minuten pro Woche"));
        foreach (var d in s.Allowlist)
        {
            var row = Ui.Row();
            row.Controls.Add(Ui.Label("Freigegeben: " + d));
            row.Controls.Add(Ui.Button("Wieder sperren", (_, _) => Do(new Request { Command = Command.RemoveAllowDomain, Domain = d })));
            _col.Controls.Add(row);
        }
        foreach (var c in s.PendingChanges)
        {
            var text = c.Kind switch
            {
                ChangeKind.AllowDomain => $"Freigabe von {c.Value}",
                ChangeKind.WeeklyPauseMinutes => $"Pausen-Kontingent auf {c.Value} Minuten",
                _ => $"Wartezeit auf {Rules.FormatDuration(int.Parse(c.Value))}",
            };
            var row = Ui.Row();
            row.Controls.Add(Ui.Label($"{text}: wirksam {Ui.Time(c.EffectiveAt)}", color: Ui.Muted));
            row.Controls.Add(Ui.Button("Zurückziehen", (_, _) => Do(new Request
            {
                Command = Command.CancelSettingChange, Kind = c.Kind, Domain = c.Kind == ChangeKind.AllowDomain ? c.Value : null,
            })));
            _col.Controls.Add(row);
        }
        AddRow(
            Ui.Button("Seite fälschlich gesperrt …", (_, _) => RequestAllow()),
            Ui.Button("Einstellungen ändern …", (_, _) => ChangeSettings()),
            Ui.Button("Listen aktualisieren", (_, _) => Do(new Request { Command = Command.UpdateLists })));

        // --- Deinstallation
        _col.Controls.Add(Ui.Label("Deinstallieren", 13, FontStyle.Bold));
        if (s.UninstallReadyAt is null)
        {
            _col.Controls.Add(Ui.Label($"Deinstallieren geht nach einer Anfrage und {Rules.FormatDuration(s.CooldownMinutes)} Wartezeit.", color: Ui.Muted));
            AddRow(Ui.Button("Deinstallation anfordern …", (_, _) => RequestUninstall()));
        }
        else if (s.UninstallReadyAt > now)
        {
            _col.Controls.Add(Ui.Label($"Angefordert. Deinstallieren möglich ab {Ui.Time(s.UninstallReadyAt)}. Bis dahin bleibt alles gesperrt."));
            AddRow(Ui.Button("Anfrage zurückziehen", (_, _) => Do(new Request { Command = Command.CancelUninstall })));
        }
        else
        {
            _col.Controls.Add(Ui.Label("Die Wartezeit ist vorbei. Du kannst KlarBlock jetzt deinstallieren."));
            AddRow(
                Ui.Button("Anfrage zurückziehen", (_, _) => Do(new Request { Command = Command.CancelUninstall })),
                Ui.Button("Jetzt deinstallieren …", (_, _) => ConfirmUninstall(), primary: true));
        }
    }

    private void AddRow(params Control[] controls)
    {
        var row = Ui.Row();
        row.Controls.AddRange(controls);
        _col.Controls.Add(row);
    }

    private void Do(Request request, bool silent = false)
    {
        var r = ServiceClient.Send(request);
        if (!r.Ok) Ui.Error(this, r.Error ?? "Fehler");
        else if (!silent && r.Message is not null) Ui.Info(this, r.Message);
        Reload();
    }

    private bool Ask(string title, string intro, (string, string)[] questions, out Dictionary<string, string> answers,
        bool askUrge = false, string? domainLabel = null, QuestionDialog.Choice? choice = null)
    {
        answers = new();
        if (_status is null) return false;
        using var d = new QuestionDialog(_status, title, intro, questions, askUrge, domainLabel, choice);
        if (d.ShowDialog(this) != DialogResult.OK) return false;
        answers = d.Answers;
        return true;
    }

    private void RequestPause()
    {
        var lengths = Rules.PauseLengths.Where(m => m <= (_status?.RemainingPauseMinutes ?? 0)).Select(m => $"{m} Minuten").ToArray();
        if (!Ask("Pause anfordern",
                $"Die Pause beginnt erst {Rules.PauseDelayMinutes} Minuten nach dem Abschicken. Du kannst sie bis dahin jederzeit abbrechen.",
                new[]
                {
                    ("warum", "Warum willst du jetzt pausieren?"),
                    ("versucht", "Was hast du stattdessen schon versucht?"),
                },
                out var a, askUrge: true, choice: new QuestionDialog.Choice("dauer", "Wie lange?", lengths))) return;
        var minutes = int.Parse(a["_dauer"].Split(' ')[0]);
        Do(new Request { Command = Command.RequestPause, Minutes = minutes, Answers = a });
    }

    private void RequestAllow()
    {
        if (!Ask("Seite freigeben",
                $"Für Seiten, die fälschlich gesperrt sind. Die Freigabe wird erst nach {Rules.FormatDuration(_status?.CooldownMinutes ?? 0)} wirksam.",
                new[] { ("warum", "Warum ist diese Seite fälschlich gesperrt?") },
                out var a, domainLabel: "Adresse der Seite (z. B. beispiel.de)")) return;
        Do(new Request { Command = Command.RequestAllowDomain, Domain = a["_domain"], Answers = a });
    }

    private void ChangeSettings()
    {
        if (_status is null) return;
        using var f = new SettingsDialog(_status);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        foreach (var (kind, value) in f.Changes)
        {
            var stricter = kind == ChangeKind.WeeklyPauseMinutes ? value <= _status.WeeklyPauseMinutes : value >= _status.CooldownMinutes;
            var answers = new Dictionary<string, string>();
            if (!stricter && !Ask("Einstellung lockern",
                    $"Lockerungen werden erst nach {Rules.FormatDuration(_status.CooldownMinutes)} wirksam.",
                    new[] { ("warum", "Warum brauchst du das?"), ("anders", "Was könntest du stattdessen ändern?") },
                    out answers)) continue;
            Do(new Request { Command = Command.ChangeSetting, Kind = kind, Value = value, Answers = answers });
        }
    }

    private void RequestUninstall()
    {
        if (!Ask("Deinstallation anfordern",
                $"Nach dem Abschicken beginnt die Wartezeit von {Rules.FormatDuration(_status?.CooldownMinutes ?? 0)}. So lange bleibt alles gesperrt.",
                new[]
                {
                    ("warum", "Warum willst du KlarBlock entfernen?"),
                    ("veraendert", "Was hat sich seit der Installation verändert?"),
                    ("wem", "Wem könntest du vorher davon erzählen?"),
                },
                out var a, askUrge: true)) return;
        Do(new Request { Command = Command.RequestUninstall, Answers = a });
    }

    private void ConfirmUninstall()
    {
        if (!Ask("Jetzt deinstallieren",
                "Letzter Schritt. Danach entfernt KlarBlock die Sperre und Windows deinstalliert das Programm.",
                new[] { ("vorsatz", "Was nimmst du dir für die nächsten 30 Tage vor?") },
                out var a)) return;
        var r = ServiceClient.Send(new Request { Command = Command.ConfirmUninstall, Answers = a });
        if (!r.Ok) { Ui.Error(this, r.Error ?? "Fehler"); Reload(); return; }
        LaunchUninstaller();
    }

    private void LaunchUninstaller()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Paths.Uninstaller) { UseShellExecute = true });
            Application.Exit();
        }
        catch (Exception)
        {
            Ui.Info(this, "Die Sperre ist entfernt. Deinstalliere KlarBlock jetzt über Einstellungen > Apps.");
        }
    }
}

/// <summary>Kontingent und Wartezeit ändern.</summary>
internal sealed class SettingsDialog : Form
{
    private readonly NumericUpDown _quota;
    private readonly ComboBox _cooldown;
    private readonly StatusInfo _s;
    public List<(ChangeKind, int)> Changes { get; } = new();

    public SettingsDialog(StatusInfo s)
    {
        _s = s;
        Ui.Style(this, "Einstellungen");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var col = Ui.Column(new Padding(24, 18, 24, 18));
        col.Controls.Add(Ui.Label("Strenger gilt sofort. Lockerer gilt erst nach der Wartezeit und braucht ein Formular.", color: Ui.Muted));
        col.Controls.Add(Ui.Label("Pausen-Kontingent pro Woche (Minuten)", style: FontStyle.Bold));
        _quota = new NumericUpDown { Minimum = 0, Maximum = Rules.MaxWeeklyPauseMinutes, Increment = 15, Value = s.WeeklyPauseMinutes, Width = 90 };
        col.Controls.Add(_quota);
        col.Controls.Add(Ui.Label("Wartezeit", style: FontStyle.Bold));
        _cooldown = Ui.CooldownPicker(s.CooldownMinutes);
        col.Controls.Add(_cooldown);
        var row = Ui.Row();
        row.Controls.Add(Ui.Button("Speichern", (_, _) => Save(), primary: true));
        row.Controls.Add(Ui.Button("Abbrechen", (_, _) => { DialogResult = DialogResult.Cancel; Close(); }));
        col.Controls.Add(row);
        Controls.Add(col);
    }

    private void Save()
    {
        if ((int)_quota.Value != _s.WeeklyPauseMinutes) Changes.Add((ChangeKind.WeeklyPauseMinutes, (int)_quota.Value));
        if (Ui.Minutes(_cooldown) != _s.CooldownMinutes) Changes.Add((ChangeKind.CooldownMinutes, Ui.Minutes(_cooldown)));
        DialogResult = DialogResult.OK;
        Close();
    }
}
