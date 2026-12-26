using KlarBlock.Core;

namespace KlarBlock.App;

/// <summary>
/// Vollbild-Popup bei jedem Versuch. Verschwindet erst nach dem Countdown
/// und wenn ein eigener Grund Wort für Wort abgetippt wurde.
/// Ist die Domain keine eindeutige Pornoseite (z. B. ein Werbe-Server), kann sie direkt freigegeben werden.
/// </summary>
internal sealed class NagForm : Form
{
    public const int CountdownSeconds = 30;

    private readonly string _target;
    private readonly TextBox _input;
    private readonly Button _button;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private int _remaining = CountdownSeconds;
    private bool _allowClose;

    public NagForm(StatusInfo status, BlockedEvent e)
    {
        Ui.Style(this, "KlarBlock");
        FormBorderStyle = FormBorderStyle.None;
        WindowState = FormWindowState.Maximized;
        TopMost = true;
        ShowInTaskbar = true;
        KeyPreview = true;

        var reasons = status.Reasons.Count > 0 ? status.Reasons : new List<string> { "Ich will frei sein." };
        _target = reasons[Random.Shared.Next(reasons.Count)];

        var col = Ui.Column(new Padding(0));
        col.Controls.Add(Ui.Label("STOPP.", 54, FontStyle.Bold, Ui.Accent));
        col.Controls.Add(Ui.Label($"Gerade wolltest du: {e.What}", 13, color: Ui.Muted, maxWidth: 900));
        if (e.AttemptsToday > 1)
            col.Controls.Add(Ui.Label($"Das ist heute dein {e.AttemptsToday}. Versuch.", 13, color: Ui.Muted));
        col.Controls.Add(Ui.Label("Deshalb hast du KlarBlock installiert:", 18, FontStyle.Bold));
        foreach (var r in reasons) col.Controls.Add(Ui.Label("•  " + r, 15, maxWidth: 900));
        if (!string.IsNullOrWhiteSpace(status.Letter))
        {
            col.Controls.Add(Ui.Label("Dein Brief an dich selbst:", 13, FontStyle.Bold));
            col.Controls.Add(Ui.Label(status.Letter, 13, FontStyle.Italic, maxWidth: 900));
        }
        col.Controls.Add(Ui.Label(Ui.Tips[Random.Shared.Next(Ui.Tips.Length)], 14, color: Ui.Accent));
        col.Controls.Add(Ui.Label("Tipp diesen Grund ab, um weiterzumachen. Kleine Tippfehler, Groß-/Kleinschreibung und Satzzeichen sind egal:", 12, color: Ui.Muted));
        col.Controls.Add(Ui.Label($"„{_target}“", 15, FontStyle.Bold, maxWidth: 900));
        _input = Ui.TextBox(noPaste: true);
        _input.Width = 800;
        _input.TextChanged += (_, _) => UpdateButton();
        col.Controls.Add(_input);
        _button = Ui.Button("", (_, _) => TryClose(), primary: true);
        _button.Enabled = false;
        col.Controls.Add(_button);

        if (e.AllowableDomain is { } domain)
        {
            col.Controls.Add(Ui.Label("Kam das von einem Werbebanner auf einer normalen Seite?", 12, color: Ui.Muted));
            col.Controls.Add(Ui.Button($"Das war nur Werbung: {domain} freigeben", (_, _) => AllowAd(domain)));
        }

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Ui.Bg };
        scroll.Controls.Add(col);
        Controls.Add(scroll);
        scroll.Resize += (_, _) => col.Location = new Point(
            Math.Max(20, (scroll.ClientSize.Width - col.Width) / 2), Math.Max(20, (scroll.ClientSize.Height - col.Height) / 2));

        _timer.Tick += (_, _) =>
        {
            if (_remaining > 0) _remaining--;
            UpdateButton();
            if (_remaining > 0) { TopMost = true; Activate(); }
            else _timer.Stop();
        };
        Shown += (_, _) => { _timer.Start(); _input.Focus(); UpdateButton(); };
        KeyDown += (_, k) => { if (k.Alt && k.KeyCode == Keys.F4) k.Handled = true; };
    }

    private void UpdateButton()
    {
        if (_remaining > 0) { _button.Text = $"Warte noch {_remaining} s"; _button.Enabled = false; }
        else if (Rules.TypedMatches(_target, _input.Text)) { _button.Text = "Ich bleibe stark"; _button.Enabled = true; }
        else { _button.Text = "Grund genau abtippen"; _button.Enabled = false; }
    }

    private void TryClose()
    {
        if (_remaining > 0 || !Rules.TypedMatches(_target, _input.Text)) return;
        _allowClose = true;
        Close();
    }

    private void AllowAd(string domain)
    {
        var answer = MessageBox.Show(this,
            $"{domain} wird sofort freigegeben und nicht mehr gesperrt.\n\n" +
            "Mach das nur, wenn es wirklich Werbung war und du keine Pornoseite öffnen wolltest. " +
            "Die Freigabe wird protokolliert und lässt sich im Statusfenster zurücknehmen.",
            "Werbung freigeben", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        var r = ServiceClient.Send(new Request { Command = Command.AllowDomain, Domain = domain });
        if (!r.Ok) { Ui.Error(this, r.Error ?? "Fehler"); return; }
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Schließen nur über den Knopf. Beim Abmelden/Herunterfahren nicht blockieren.
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
