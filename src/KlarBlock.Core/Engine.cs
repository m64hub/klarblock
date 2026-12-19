namespace KlarBlock.Core;

/// <summary>Zugriff auf das Betriebssystem. Unter Windows im Dienst umgesetzt, in Tests gefälscht.</summary>
public interface IPlatform
{
    string ReadHosts();
    void WriteHosts(string text);
    void FlushDns();
    void SetBrowserPolicies(bool enabled);
    IEnumerable<(int Pid, string Name)> Processes();
    void Kill(int pid);
    Task<string?> DownloadAsync(string url);
    string? ReadBundledList(string fileName);

    /// <summary>Alle "Preferences"-Dateien von Opera- und Opera-GX-Profilen aller Benutzer.</summary>
    IEnumerable<string> OperaPreferenceFiles();
    string? ReadFile(string path);
    void WriteFile(string path, string text);
}

/// <summary>
/// Die ganze Logik des Dienstes ohne Windows-Abhängigkeiten: Anfragen der App beantworten,
/// Sperre durchsetzen, Pausen ein- und ausschalten, Aufrufe zählen.
/// </summary>
public sealed class Engine
{
    private readonly IPlatform _platform;
    private readonly Func<DateTimeOffset> _clock;
    private readonly string _statePath;
    private readonly string _listPath;
    private readonly AttemptLog _attempts;
    private readonly object _lock = new();

    private HashSet<string> _domains = new(StringComparer.Ordinal);
    private string _block = "";
    private DateTimeOffset _lastPolicyCheck = DateTimeOffset.MinValue;

    public State State { get; private set; }
    public event Action<BlockedEvent>? Blocked;

    public Engine(string dataDir, IPlatform platform, Func<DateTimeOffset>? clock = null)
    {
        _platform = platform;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _statePath = Path.Combine(dataDir, "state.json");
        // Neuer Dateiname, damit alte, ungefilterte Listen (mit Werbe-Domains) nicht weiter benutzt werden.
        _listPath = Path.Combine(dataDir, "blocklist-v2.txt");
        try { File.Delete(Path.Combine(dataDir, "blocklist.txt")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _attempts = new AttemptLog(Path.Combine(dataDir, "versuche.log"));
        State = State.Load(_statePath);
        LoadDomains();
    }

    public ISet<string> Domains => _domains;

    private DateTimeOffset Now => _clock();

    private void Save() => State.Save(_statePath);

    // ------------------------------------------------------------------ Blocklisten

    private void LoadDomains()
    {
        HashSet<string> raw;
        if (File.Exists(_listPath)) raw = File.ReadAllLines(_listPath).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);
        else raw = LoadBundled();
        SetDomains(raw);
    }

    private HashSet<string> LoadBundled()
    {
        var lists = new List<(bool, ISet<string>)>();
        foreach (var (_, _, file, trusted) in Blocklist.Sources)
        {
            var text = _platform.ReadBundledList(file);
            if (text is not null) lists.Add((trusted, Blocklist.Parse(text)));
        }
        var ads = _platform.ReadBundledList(Blocklist.AdReference.FileName);
        return Blocklist.Combine(lists, ads is null ? null : Blocklist.Parse(ads));
    }

    private void SetDomains(HashSet<string> raw)
    {
        _domains = Blocklist.Build(new[] { raw }, State.Allowlist);
        _block = HostsFile.RenderBlock(_domains);
    }

    /// <summary>Lädt alle Listen neu. Fällt auf die mitgelieferten Listen zurück, wenn offline.</summary>
    public async Task<int> UpdateListsAsync()
    {
        var lists = new List<(bool, ISet<string>)>();
        var anyDownloaded = false;
        foreach (var (_, url, file, trusted) in Blocklist.Sources)
        {
            var text = await _platform.DownloadAsync(url) ?? _platform.ReadBundledList(file);
            if (text is null) continue;
            var parsed = Blocklist.Parse(text);
            if (parsed.Count > 1000) { lists.Add((trusted, parsed)); anyDownloaded = true; }
        }
        if (!anyDownloaded) return _domains.Count;
        var adText = await _platform.DownloadAsync(Blocklist.AdReference.Url) ?? _platform.ReadBundledList(Blocklist.AdReference.FileName);
        var adDomains = adText is null ? null : Blocklist.Parse(adText);
        if (adDomains is { Count: < 1000 }) adDomains = null;
        var raw = Blocklist.Combine(lists, adDomains);
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_listPath)!);
            File.WriteAllLines(_listPath, raw.OrderBy(d => d, StringComparer.Ordinal));
            State.ListsUpdatedAt = Now;
            Save();
            SetDomains(raw);
            Enforce(force: true);
            return _domains.Count;
        }
    }

    public bool ListsDue => State.SetupDone && (State.ListsUpdatedAt is null || Now - State.ListsUpdatedAt > TimeSpan.FromDays(7));

    // ------------------------------------------------------------------ Durchsetzen

    private bool Active => State.SetupDone && !State.UninstallConfirmed;

    /// <summary>Regelmäßig aufrufen (alle paar Sekunden).</summary>
    public void Tick()
    {
        lock (_lock)
        {
            var listChanged = Rules.ApplyDueChanges(State, Now, out var applied);
            if (applied)
            {
                if (listChanged) SetDomains(new HashSet<string>(_domains, StringComparer.Ordinal));
                Save();
            }
            Enforce(force: listChanged);
            KillBlockedProcesses();
        }
    }

    private void Enforce(bool force)
    {
        var hosts = _platform.ReadHosts();
        var paused = Rules.IsPaused(State, Now);
        if (!Active || paused)
        {
            if (HostsFile.HasAnyBlock(hosts))
            {
                _platform.WriteHosts(HostsFile.WithoutBlock(hosts));
                _platform.FlushDns();
            }
            _blockApplied = false;
        }
        else if (force || !HostsFile.ContainsBlock(hosts, _block))
        {
            // Hat jemand die Hosts-Datei verändert, zählt das als Versuch
            if (_blockApplied && !force) Hit("Hosts-Datei wurde verändert");
            _platform.WriteHosts(HostsFile.WithBlock(hosts, _block));
            _platform.FlushDns();
            _blockApplied = true;
        }
        else
        {
            _blockApplied = true;
        }

        if (force || Now - _lastPolicyCheck > TimeSpan.FromMinutes(1))
        {
            _platform.SetBrowserPolicies(Active);
            _lastPolicyCheck = Now;
        }
    }

    private bool _blockApplied;

    private void KillBlockedProcesses()
    {
        if (!Active) return;
        var processes = _platform.Processes().ToList();
        foreach (var (pid, name) in processes)
        {
            if (!Blocklist.BlockedProcesses.Contains(name)) continue;
            _platform.Kill(pid);
            Hit(name + ".exe");
        }
        if (!Rules.IsPaused(State, Now)) CheckOperaVpn(processes);
    }

    /// <summary>
    /// Opera-VPN: Ist es in einem Profil eingeschaltet, wird Opera beendet und das VPN in der Profildatei ausgeschaltet.
    /// Danach lässt sich Opera ganz normal wieder öffnen, nur ohne VPN.
    /// </summary>
    private DateTimeOffset _lastOperaCheck = DateTimeOffset.MinValue;

    private void CheckOperaVpn(List<(int Pid, string Name)> processes)
    {
        // Läuft Opera, bei jedem Durchlauf prüfen, sonst nur alle 30 Sekunden.
        var operaRunning = processes.Any(p => string.Equals(p.Name, OperaVpn.ProcessName, StringComparison.OrdinalIgnoreCase));
        if (!operaRunning && Now - _lastOperaCheck < TimeSpan.FromSeconds(30)) return;
        _lastOperaCheck = Now;
        var enabled = _platform.OperaPreferenceFiles()
            .Select(f => (File: f, Text: _platform.ReadFile(f)))
            .Where(x => x.Text is not null && OperaVpn.IsEnabled(x.Text))
            .ToList();
        if (enabled.Count == 0) return;

        // Frisch abfragen: Opera kann seit der letzten Prozessliste gestartet worden sein.
        var running = _platform.Processes().Where(p => string.Equals(p.Name, OperaVpn.ProcessName, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var (pid, _) in running) _platform.Kill(pid);
        if (running.Count > 0) Hit("Opera-VPN");

        foreach (var (file, _) in enabled)
        {
            // Nach dem Beenden neu lesen: Opera kann die Datei kurz vorher noch geschrieben haben.
            var current = _platform.ReadFile(file);
            var fixedText = current is null ? null : OperaVpn.Disable(current);
            if (fixedText is not null) _platform.WriteFile(file, fixedText);
        }
    }

    /// <summary>Ein Aufruf ist am Listener angekommen. True, wenn er gesperrt war.</summary>
    public bool OnConnection(string? host)
    {
        if (host is null || !Active || Rules.IsPaused(State, Now)) return false;
        if (!Blocklist.IsBlocked(host, _domains)) return false;
        Hit(host);
        return true;
    }

    private void Hit(string what)
    {
        _attempts.Add(Now, what);
        Blocked?.Invoke(new BlockedEvent { What = what, At = Now, AttemptsToday = _attempts.CountSince(Now.Date) });
    }

    // ------------------------------------------------------------------ Anfragen der App

    public Response Handle(Request r)
    {
        lock (_lock)
        {
            try
            {
                var message = HandleCore(r);
                return new Response { Ok = true, Message = message, Status = Status() };
            }
            catch (RuleException e)
            {
                return new Response { Ok = false, Error = e.Message, Status = Status() };
            }
        }
    }

    private string? HandleCore(Request r)
    {
        var now = Now;
        switch (r.Command)
        {
            case Command.Status:
                return null;

            case Command.Setup:
            {
                if (State.SetupDone && !State.UninstallConfirmed) throw new RuleException("KlarBlock ist schon eingerichtet.");
                var reasons = (r.Reasons ?? new()).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                var cooldown = r.CooldownMinutes ?? Rules.DefaultCooldownMinutes;
                var quota = r.WeeklyPauseMinutes ?? Rules.DefaultWeeklyPauseMinutes;
                var error = Rules.CheckSetup(reasons, cooldown, quota);
                if (error is not null) throw new RuleException(error);
                State = new State
                {
                    SetupDone = true, Reasons = reasons, Letter = (r.Letter ?? "").Trim(), InstalledAt = now,
                    CooldownMinutes = cooldown, WeeklyPauseMinutes = quota, ListsUpdatedAt = State.ListsUpdatedAt,
                };
                Save();
                SetDomains(new HashSet<string>(_domains, StringComparer.Ordinal));
                Enforce(force: true);
                return "KlarBlock ist aktiv.";
            }

            case Command.RequestPause:
            {
                RequireAnswers(r);
                var p = Rules.RequestPause(State, r.Minutes ?? 0, now);
                Journal("Pause angefordert", r.Answers!);
                Save();
                return $"Pause beginnt um {p.StartsAt:HH:mm} Uhr und dauert {p.Minutes} Minuten.";
            }

            case Command.CancelPause:
                if (!Rules.CancelPause(State, now)) throw new RuleException("Es gibt keine Pause.");
                Save();
                Enforce(force: true);
                return "Pause beendet. Stark!";

            case Command.RequestUninstall:
                RequireAnswers(r);
                Rules.RequestUninstall(State, now);
                Journal("Deinstallation angefordert", r.Answers!);
                Save();
                return $"Deinstallation möglich ab {Rules.UninstallReadyAt(State):dd.MM.yyyy HH:mm} Uhr.";

            case Command.CancelUninstall:
                Rules.CancelUninstall(State);
                Save();
                return "Anfrage zurückgezogen. Gute Entscheidung.";

            case Command.ConfirmUninstall:
                RequireAnswers(r);
                if (!Rules.CanConfirmUninstall(State, now)) throw new RuleException("Die Wartezeit ist noch nicht vorbei.");
                Journal("Deinstallation bestätigt", r.Answers!);
                State.UninstallConfirmed = true;
                Save();
                Enforce(force: true);
                return "Sperre entfernt. Der Windows-Deinstaller startet jetzt.";

            case Command.ChangeSetting:
            {
                if (r.Kind is null || r.Value is null) throw new RuleException("Ungültige Anfrage.");
                var stricter = r.Kind == ChangeKind.WeeklyPauseMinutes ? r.Value <= State.WeeklyPauseMinutes : r.Value >= State.CooldownMinutes;
                if (!stricter) RequireAnswers(r);
                var immediate = Rules.RequestSettingChange(State, r.Kind.Value, r.Value.Value, now);
                if (!immediate) Journal("Lockerung angefordert", r.Answers!);
                Save();
                return immediate ? "Gespeichert." : $"Wird nach der Wartezeit von {Rules.FormatDuration(State.CooldownMinutes)} wirksam.";
            }

            case Command.CancelSettingChange:
                if (r.Kind is null) throw new RuleException("Ungültige Anfrage.");
                Rules.CancelPendingChange(State, r.Kind.Value, r.Domain ?? r.Value?.ToString() ?? "");
                if (r.Kind != ChangeKind.AllowDomain) State.PendingChanges.RemoveAll(c => c.Kind == r.Kind);
                Save();
                return "Zurückgezogen.";

            case Command.RequestAllowDomain:
            {
                RequireAnswers(r);
                var c = Rules.RequestAllowDomain(State, r.Domain ?? "", now);
                Journal("Freigabe angefordert: " + c.Value, r.Answers!);
                Save();
                return $"{c.Value} wird am {c.EffectiveAt:dd.MM. 'um' HH:mm} Uhr freigegeben.";
            }

            case Command.RemoveAllowDomain:
                Rules.RemoveAllowDomain(State, r.Domain ?? "");
                Save();
                LoadDomains();
                Enforce(force: true);
                return "Seite ist wieder gesperrt.";

            case Command.UpdateLists:
                _ = UpdateListsAsync();
                return "Blocklisten werden aktualisiert.";

            default:
                throw new RuleException("Unbekannter Befehl.");
        }
    }

    private static void RequireAnswers(Request r)
    {
        if (r.Answers is null || !Rules.AnswersValid(r.Answers))
            throw new RuleException($"Bitte beantworte jede Frage mit mindestens {Rules.MinAnswerLength} Zeichen.");
    }

    private void Journal(string kind, Dictionary<string, string> answers) =>
        State.Journal.Add(new JournalEntry { At = Now, Kind = kind, Answers = answers });

    public StatusInfo Status()
    {
        var now = Now;
        var pause = Rules.CurrentOrPendingPause(State, now);
        return new StatusInfo
        {
            SetupDone = State.SetupDone,
            Reasons = State.Reasons,
            Letter = State.Letter,
            InstalledAt = State.InstalledAt,
            DaysActive = State.SetupDone ? (int)(now - State.InstalledAt).TotalDays : 0,
            AttemptsToday = _attempts.CountSince(now.Date),
            AttemptsThisWeek = _attempts.CountSince(Rules.WeekStart(now).DateTime),
            CooldownMinutes = State.CooldownMinutes,
            WeeklyPauseMinutes = State.WeeklyPauseMinutes,
            RemainingPauseMinutes = Rules.RemainingPauseMinutes(State, now),
            Paused = Rules.IsPaused(State, now),
            PauseStartsAt = pause?.StartsAt,
            PauseEndsAt = pause?.PlannedEnd,
            UninstallRequestedAt = State.UninstallRequestedAt,
            UninstallReadyAt = Rules.UninstallReadyAt(State),
            UninstallConfirmed = State.UninstallConfirmed,
            PendingChanges = State.PendingChanges,
            Allowlist = State.Allowlist,
            DomainCount = _domains.Count,
            ListsUpdatedAt = State.ListsUpdatedAt,
            HostsOk = !Active || Rules.IsPaused(State, now) || HostsFile.ContainsBlock(_platform.ReadHosts(), _block),
        };
    }

    /// <summary>Für den Deinstaller: Sperre und Richtlinien vollständig entfernen.</summary>
    public void Cleanup()
    {
        lock (_lock)
        {
            var hosts = _platform.ReadHosts();
            if (HostsFile.HasAnyBlock(hosts)) _platform.WriteHosts(HostsFile.WithoutBlock(hosts));
            _platform.FlushDns();
            _platform.SetBrowserPolicies(false);
        }
    }
}

/// <summary>Einfaches Protokoll der Versuche: eine Zeile pro Versuch.</summary>
public sealed class AttemptLog(string path)
{
    private readonly List<DateTimeOffset> _cache = Read(path);

    private static List<DateTimeOffset> Read(string path)
    {
        try
        {
            return File.ReadAllLines(path)
                .Select(l => DateTimeOffset.TryParse(l.Split('\t')[0], out var t) ? t : (DateTimeOffset?)null)
                .Where(t => t is not null).Select(t => t!.Value).ToList();
        }
        catch (IOException) { return new(); }
    }

    public void Add(DateTimeOffset at, string what)
    {
        _cache.Add(at);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{at:O}\t{what}\n");
        }
        catch (IOException) { }
    }

    public int CountSince(DateTime localStart) => _cache.Count(t => t.LocalDateTime >= localStart);
}
