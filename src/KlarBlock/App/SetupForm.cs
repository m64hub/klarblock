using KlarBlock.Core;

namespace KlarBlock.App;

/// <summary>Einrichtung nach der Installation: Gründe, Brief, Wartezeit, Pausen-Kontingent.</summary>
internal sealed class SetupForm : Form
{
    private readonly TextBox _reasons;
    private readonly TextBox _letter;
    private readonly NumericUpDown _cooldown;
    private readonly NumericUpDown _quota;

    public SetupForm()
    {
        Ui.Style(this, "KlarBlock einrichten");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var col = Ui.Column(new Padding(28, 20, 28, 20));
        col.Controls.Add(Ui.Label("KlarBlock", 24, FontStyle.Bold));
        col.Controls.Add(Ui.Label(
            "KlarBlock sperrt über 100.000 Pornoseiten, Tor und bekannte Umgehungs-Tools. " +
            "Wenn du es trotzdem versuchst, zeigt dir KlarBlock deine eigenen Gründe.", color: Ui.Muted));

        col.Controls.Add(Ui.Label("Warum machst du das? Mindestens 3 Gründe, einer pro Zeile.", style: FontStyle.Bold));
        _reasons = Ui.TextBox(multiline: true, height: 120);
        _reasons.AcceptsReturn = true;
        col.Controls.Add(_reasons);

        col.Controls.Add(Ui.Label("Optional: ein Brief an dein zukünftiges Ich für einen schwachen Moment", style: FontStyle.Bold));
        _letter = Ui.TextBox(multiline: true, height: 70);
        _letter.AcceptsReturn = true;
        col.Controls.Add(_letter);

        col.Controls.Add(Ui.Label("Wartezeit für Deinstallation, Freigaben und Lockerungen (Stunden)", style: FontStyle.Bold));
        _cooldown = new NumericUpDown { Minimum = Rules.MinCooldownHours, Maximum = Rules.MaxCooldownHours, Value = Rules.DefaultCooldownHours, Width = 90 };
        col.Controls.Add(_cooldown);

        col.Controls.Add(Ui.Label("Pausen-Kontingent pro Woche (Minuten, 0 = keine Pausen)", style: FontStyle.Bold));
        _quota = new NumericUpDown { Minimum = 0, Maximum = Rules.MaxWeeklyPauseMinutes, Increment = 15, Value = Rules.DefaultWeeklyPauseMinutes, Width = 90 };
        col.Controls.Add(_quota);
        col.Controls.Add(Ui.Label(
            "Strenger stellen geht später jederzeit sofort. Lockerer stellen geht nur mit Formular und Wartezeit.",
            9.5f, color: Ui.Muted));

        col.Controls.Add(Ui.Button("Blocker aktivieren", (_, _) => Activate_(), primary: true));
        Controls.Add(col);
    }

    private void Activate_()
    {
        var reasons = _reasons.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var error = Rules.CheckSetup(reasons, (int)_cooldown.Value, (int)_quota.Value);
        if (error is not null) { Ui.Error(this, error); return; }

        var r = ServiceClient.Send(new Request
        {
            Command = Command.Setup, Reasons = reasons, Letter = _letter.Text.Trim(),
            CooldownHours = (int)_cooldown.Value, WeeklyPauseMinutes = (int)_quota.Value,
        });
        if (!r.Ok) { Ui.Error(this, r.Error ?? "Fehler"); return; }
        Ui.Info(this, "KlarBlock ist aktiv. Du schaffst das.\n\nDas Schild-Symbol unten rechts in der Taskleiste öffnet den Status.");
        DialogResult = DialogResult.OK;
        Close();
    }
}
