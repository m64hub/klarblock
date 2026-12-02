namespace KlarBlock.App;

/// <summary>Farben, Schriften und kleine Bausteine für alle Fenster.</summary>
internal static class Ui
{
    public static readonly Color Bg = Color.FromArgb(16, 20, 24);
    public static readonly Color Panel = Color.FromArgb(30, 36, 42);
    public static readonly Color Fg = Color.FromArgb(242, 242, 242);
    public static readonly Color Muted = Color.FromArgb(154, 164, 173);
    public static readonly Color Accent = Color.FromArgb(255, 92, 92);
    public static readonly Color Ok = Color.FromArgb(110, 200, 140);

    public static Font F(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);

    public static void Style(Form f, string title)
    {
        f.Text = title;
        f.BackColor = Bg;
        f.ForeColor = Fg;
        f.Font = F(10.5f);
        f.StartPosition = FormStartPosition.CenterScreen;
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.Icon = SystemIcons.Shield;
    }

    public static Label Label(string text, float size = 10.5f, FontStyle style = FontStyle.Regular, Color? color = null, int maxWidth = 640) =>
        new()
        {
            Text = text, Font = F(size, style), ForeColor = color ?? Fg, AutoSize = true,
            MaximumSize = new Size(maxWidth, 0), Margin = new Padding(0, 4, 0, 4),
        };

    public static Button Button(string text, EventHandler onClick, bool primary = false)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(10, 4, 10, 4),
            BackColor = primary ? Accent : Panel, ForeColor = Fg, Margin = new Padding(0, 6, 8, 6),
            Font = F(10.5f, primary ? FontStyle.Bold : FontStyle.Regular),
        };
        b.FlatAppearance.BorderColor = primary ? Accent : Muted;
        b.Click += onClick;
        return b;
    }

    public static TextBox TextBox(bool multiline = false, int height = 0, bool noPaste = false)
    {
        var t = new TextBox
        {
            Multiline = multiline, Width = 620, BackColor = Panel, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle,
            Font = F(11f), Margin = new Padding(0, 2, 0, 10), ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
        };
        if (multiline) t.Height = height;
        if (noPaste) NoPaste(t);
        return t;
    }

    /// <summary>Abtippen erzwingen: Einfügen und Kontextmenü sperren.</summary>
    public static void NoPaste(TextBox t)
    {
        t.ShortcutsEnabled = false;
        t.ContextMenuStrip = new ContextMenuStrip();
        t.KeyDown += (_, e) =>
        {
            if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert)) e.SuppressKeyPress = true;
        };
    }

    public static FlowLayoutPanel Column(Padding padding) => new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = padding, BackColor = Bg,
    };

    public static FlowLayoutPanel Row() => new()
    {
        FlowDirection = FlowDirection.LeftToRight, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = new Padding(0, 6, 0, 0), BackColor = Bg,
    };

    public static void Error(IWin32Window? owner, string text) =>
        MessageBox.Show(owner, text, "KlarBlock", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static void Info(IWin32Window? owner, string text) =>
        MessageBox.Show(owner, text, "KlarBlock", MessageBoxButtons.OK, MessageBoxIcon.Information);

    /// <summary>Auswahlliste für die Wartezeit (10 Minuten bis 7 Tage).</summary>
    public static ComboBox CooldownPicker(int currentMinutes)
    {
        var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, BackColor = Panel, ForeColor = Fg };
        var choices = Core.Rules.CooldownChoices.Union(new[] { currentMinutes }).OrderBy(m => m).ToList();
        foreach (var m in choices) cb.Items.Add(new DurationItem(m));
        cb.SelectedIndex = choices.IndexOf(currentMinutes);
        return cb;
    }

    public static int Minutes(ComboBox cb) => ((DurationItem)cb.SelectedItem!).Minutes;

    private sealed record DurationItem(int Minutes)
    {
        public override string ToString() => Core.Rules.FormatDuration(Minutes);
    }

    public static string Time(DateTimeOffset? t) => t is null ? "" : t.Value.ToLocalTime().ToString("dd.MM.yyyy 'um' HH:mm 'Uhr'");

    public static readonly string[] Tips =
    {
        "Steh jetzt auf und geh für 5 Minuten aus dem Zimmer.",
        "Trink ein Glas kaltes Wasser.",
        "Mach 20 Liegestütze oder Kniebeugen.",
        "Schreib einem Freund eine Nachricht. Egal was.",
        "Geh duschen. Kalt, wenn du dich traust.",
        "Der Drang ist eine Welle. Er geht in 10 bis 20 Minuten vorbei.",
    };
}
