using KlarBlock.Core;

namespace KlarBlock.App;

/// <summary>
/// Das lästige Formular vor Pause, Freigabe, Lockerung und Deinstallation:
/// Fragen beantworten, alle Gründe lesen, einen Grund abtippen.
/// Antworten mit "_" am Anfang sind Auswahlfelder und zählen nicht als Freitext.
/// </summary>
internal sealed class QuestionDialog : Form
{
    public sealed record Choice(string Key, string Label, string[] Options);

    private readonly Dictionary<string, TextBox> _answers = new();
    private readonly Dictionary<string, ComboBox> _choices = new();
    private readonly TextBox? _domain;
    private readonly TrackBar? _urge;
    private readonly TextBox _retype;
    private readonly string _target;

    public Dictionary<string, string> Answers { get; } = new();

    public QuestionDialog(StatusInfo status, string title, string intro, IEnumerable<(string Key, string Label)> questions,
        bool askUrge = false, string? domainLabel = null, Choice? choice = null)
    {
        Ui.Style(this, title);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var col = Ui.Column(new Padding(24, 18, 24, 18));
        col.Controls.Add(Ui.Label(title, 16, FontStyle.Bold));
        col.Controls.Add(Ui.Label(intro, color: Ui.Muted));

        if (choice is not null)
        {
            col.Controls.Add(Ui.Label(choice.Label, style: FontStyle.Bold));
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, BackColor = Ui.Panel, ForeColor = Ui.Fg };
            cb.Items.AddRange(choice.Options);
            cb.SelectedIndex = 0;
            _choices[choice.Key] = cb;
            col.Controls.Add(cb);
        }
        if (domainLabel is not null)
        {
            col.Controls.Add(Ui.Label(domainLabel, style: FontStyle.Bold));
            _domain = Ui.TextBox();
            col.Controls.Add(_domain);
        }
        if (askUrge)
        {
            col.Controls.Add(Ui.Label("Wie stark ist der Drang gerade? (1 = kaum, 10 = sehr stark)", style: FontStyle.Bold));
            _urge = new TrackBar { Minimum = 1, Maximum = 10, Value = 5, Width = 620, TickStyle = TickStyle.BottomRight, BackColor = Ui.Bg };
            col.Controls.Add(_urge);
        }
        foreach (var (key, label) in questions)
        {
            col.Controls.Add(Ui.Label(label, style: FontStyle.Bold));
            var t = Ui.TextBox(multiline: true, height: 60, noPaste: true);
            _answers[key] = t;
            col.Controls.Add(t);
        }

        col.Controls.Add(Ui.Label("Lies deine Gründe noch einmal:", style: FontStyle.Bold));
        foreach (var r in status.Reasons) col.Controls.Add(Ui.Label("•  " + r));
        var reasons = status.Reasons.Count > 0 ? status.Reasons : new List<string> { "Ich will frei sein." };
        _target = reasons[Random.Shared.Next(reasons.Count)];
        col.Controls.Add(Ui.Label($"Tipp ab: „{_target}“", style: FontStyle.Bold, color: Ui.Accent));
        col.Controls.Add(Ui.Label("Kleine Tippfehler, Groß-/Kleinschreibung und Satzzeichen sind egal.", 9.5f, color: Ui.Muted));
        _retype = Ui.TextBox(noPaste: true);
        col.Controls.Add(_retype);

        var row = Ui.Row();
        row.Controls.Add(Ui.Button("Abschicken", (_, _) => Submit(), primary: true));
        row.Controls.Add(Ui.Button("Lieber doch nicht", (_, _) => { DialogResult = DialogResult.Cancel; Close(); }));
        col.Controls.Add(row);
        Controls.Add(col);
    }

    private void Submit()
    {
        foreach (var (key, box) in _answers)
        {
            if (box.Text.Trim().Length < Rules.MinAnswerLength)
            {
                Ui.Error(this, $"Bitte beantworte jede Frage ausführlich (mindestens {Rules.MinAnswerLength} Zeichen).");
                box.Focus();
                return;
            }
        }
        if (_domain is not null && Blocklist.NormalizeDomain(_domain.Text) is null)
        {
            Ui.Error(this, "Bitte gib eine gültige Adresse ein, z. B. beispiel.de");
            return;
        }
        if (!Rules.TypedMatches(_target, _retype.Text))
        {
            Ui.Error(this, "Der abgetippte Grund weicht zu stark ab. Schau noch mal auf den Text oben.");
            return;
        }
        foreach (var (key, box) in _answers) Answers[key] = box.Text.Trim();
        foreach (var (key, cb) in _choices) Answers["_" + key] = cb.SelectedItem?.ToString() ?? "";
        if (_domain is not null) Answers["_domain"] = _domain.Text.Trim();
        if (_urge is not null) Answers["_drang"] = _urge.Value.ToString();
        DialogResult = DialogResult.OK;
        Close();
    }
}
