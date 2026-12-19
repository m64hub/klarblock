using System.Net.Security;
using System.Net.Sockets;
using KlarBlock.Core;
using Xunit;

namespace KlarBlock.Tests;

public class BlocklistTests
{
    [Fact]
    public void ParsesHostsAndPlainFormats()
    {
        var text = "# kommentar\n0.0.0.0 example-porn.com\n127.0.0.1 a.example.net b.example.net # x\n0.0.0.0 localhost\nplain-domain.org\n::1 ip6-localhost\nnot a domain!!\n";
        Assert.Equal(new[] { "a.example.net", "b.example.net", "example-porn.com", "plain-domain.org" },
            Blocklist.Parse(text).OrderBy(x => x));
    }

    [Fact]
    public void BuildAddsBypassAndWwwAndRemovesAllowlist()
    {
        var set = Blocklist.Build(new[] { new[] { "example.com", "harmlos.de" } }, new[] { "harmlos.de" });
        Assert.Contains("www.example.com", set);
        Assert.Contains("dist.torproject.org", set);
        Assert.Contains("api.sec-tunnel.com", set);   // Opera-VPN
        Assert.Contains("api.surfeasy.com", set);
        Assert.DoesNotContain("harmlos.de", set);
        Assert.DoesNotContain("www.harmlos.de", set);
    }

    [Theory]
    [InlineData("example.com", true)]
    [InlineData("de.cdn.example.com", true)]
    [InlineData("EXAMPLE.com.", true)]
    [InlineData("notexample.com", false)]
    [InlineData("com", false)]
    public void IsBlockedIncludesSubdomains(string host, bool expected) =>
        Assert.Equal(expected, Blocklist.IsBlocked(host, new HashSet<string> { "example.com" }));
}

public class HostsTests
{
    [Fact]
    public void KeepsUserLinesAndIsIdempotent()
    {
        var domains = Enumerable.Range(0, 20).Select(i => $"site{i}.com").ToList();
        var block = HostsFile.RenderBlock(domains);
        var hosts = "127.0.0.1 meinserver.local\r\n";
        var once = HostsFile.WithBlock(hosts, block);
        var twice = HostsFile.WithBlock(once, block);
        Assert.Equal(once, twice);
        Assert.True(HostsFile.ContainsBlock(twice, block));
        Assert.Equal(3, twice.Split("\r\n").Count(l => l.StartsWith("127.0.0.1 site")));
        Assert.False(HostsFile.ContainsBlock(twice.Replace("site3.com", ""), block));
        Assert.Equal(hosts, HostsFile.WithoutBlock(twice));
    }
}

public class TrafficTests
{
    [Fact]
    public async Task ReadsSniFromRealTlsHandshake()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var accept = listener.AcceptTcpClientAsync();
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        using var ssl = new SslStream(client.GetStream());
        _ = ssl.AuthenticateAsClientAsync("www.blocked-site.com");
        using var server = await accept;
        var buf = new byte[8192];
        var n = await server.GetStream().ReadAsync(buf);
        Assert.Equal("www.blocked-site.com", TrafficParser.ParseSni(buf.AsSpan(0, n)));
        listener.Stop();
    }

    [Fact]
    public void ReadsHttpHost()
    {
        var req = "GET / HTTP/1.1\r\nHost: Blocked-Site.com:80\r\n\r\n"u8.ToArray();
        Assert.Equal("blocked-site.com", TrafficParser.ParseHttpHost(req));
        Assert.Null(TrafficParser.ParseSni(req));
    }
}

public class RulesTests
{
    private static readonly DateTimeOffset Wednesday = new(2026, 12, 2, 20, 0, 0, TimeSpan.FromHours(1));

    private static State Ready() => new() { SetupDone = true, Reasons = { "a", "b", "c" }, WeeklyPauseMinutes = 60 };

    [Fact]
    public void WeekStartsMonday() =>
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.FromHours(1)), Rules.WeekStart(Wednesday));

    [Fact]
    public void PauseStartsAfterDelayAndUsesQuota()
    {
        var s = Ready();
        var p = Rules.RequestPause(s, 30, Wednesday);
        Assert.False(Rules.IsPaused(s, Wednesday.AddMinutes(5)));
        Assert.True(Rules.IsPaused(s, Wednesday.AddMinutes(11)));
        Assert.False(Rules.IsPaused(s, p.PlannedEnd));
        Assert.Equal(30, Rules.RemainingPauseMinutes(s, Wednesday.AddHours(2)));
        Assert.Throws<RuleException>(() => Rules.RequestPause(s, 60, Wednesday.AddHours(2)));
        Rules.RequestPause(s, 30, Wednesday.AddHours(2));
        Assert.Contains("aufgebraucht", Rules.CheckPauseRequest(s, 15, Wednesday.AddHours(4)));
        // Neue Woche, neues Kontingent
        Assert.Null(Rules.CheckPauseRequest(s, 60, Wednesday.AddDays(5)));
    }

    [Fact]
    public void CancelledPauseOnlyCountsElapsedTime()
    {
        var s = Ready();
        Rules.RequestPause(s, 60, Wednesday);
        Rules.CancelPause(s, Wednesday.AddMinutes(5)); // noch in der Wartezeit
        Assert.Equal(60, Rules.RemainingPauseMinutes(s, Wednesday.AddMinutes(6)));
        Rules.RequestPause(s, 30, Wednesday.AddMinutes(6));
        Rules.CancelPause(s, Wednesday.AddMinutes(26)); // 10 Minuten gelaufen
        Assert.Equal(50, Rules.RemainingPauseMinutes(s, Wednesday.AddMinutes(30)));
    }

    [Fact]
    public void StricterSettingsApplyNowLooserAfterCooldown()
    {
        var s = Ready();
        s.CooldownMinutes = 24 * 60;
        Assert.True(Rules.RequestSettingChange(s, ChangeKind.WeeklyPauseMinutes, 30, Wednesday));
        Assert.Equal(30, s.WeeklyPauseMinutes);
        Assert.False(Rules.RequestSettingChange(s, ChangeKind.WeeklyPauseMinutes, 120, Wednesday));
        Assert.Equal(30, s.WeeklyPauseMinutes);
        Rules.ApplyDueChanges(s, Wednesday.AddHours(23), out var a1);
        Assert.False(a1);
        Rules.ApplyDueChanges(s, Wednesday.AddHours(24), out var a2);
        Assert.True(a2);
        Assert.Equal(120, s.WeeklyPauseMinutes);
        Assert.False(Rules.RequestSettingChange(s, ChangeKind.CooldownMinutes, 10, Wednesday));
        Assert.Throws<RuleException>(() => Rules.RequestSettingChange(s, ChangeKind.CooldownMinutes, 5, Wednesday));
        Assert.True(Rules.RequestSettingChange(s, ChangeKind.CooldownMinutes, 48 * 60, Wednesday));
        Assert.Empty(s.PendingChanges);
    }

    [Fact]
    public void AllowDomainWaitsAndRejectsBypassSites()
    {
        var s = Ready();
        Rules.RequestAllowDomain(s, "https://www.Harmlos-Blog.de/artikel", Wednesday);
        Assert.Equal("harmlos-blog.de", s.PendingChanges.Single().Value);
        Assert.Throws<RuleException>(() => Rules.RequestAllowDomain(s, "torproject.org", Wednesday));
        Assert.True(Rules.ApplyDueChanges(s, Wednesday.AddHours(25), out _));
        Assert.Contains("harmlos-blog.de", s.Allowlist);
    }

    [Fact]
    public void UninstallWithMinimumCooldownOfTenMinutes()
    {
        var s = Ready();
        s.CooldownMinutes = Rules.MinCooldownMinutes;
        Rules.RequestUninstall(s, Wednesday);
        Assert.False(Rules.CanConfirmUninstall(s, Wednesday.AddMinutes(9)));
        Assert.True(Rules.CanConfirmUninstall(s, Wednesday.AddMinutes(10)));
        Assert.Null(Rules.CheckSetup(new[] { "Grund eins hier", "Grund zwei hier", "Grund drei hier" }, 10, 60));
        Assert.NotNull(Rules.CheckSetup(new[] { "Grund eins hier", "Grund zwei hier", "Grund drei hier" }, 5, 60));
    }

    [Fact]
    public void UninstallNeedsCooldown()
    {
        var s = Ready();
        Rules.RequestUninstall(s, Wednesday);
        Assert.False(Rules.CanConfirmUninstall(s, Wednesday.AddHours(23)));
        Assert.True(Rules.CanConfirmUninstall(s, Wednesday.AddHours(24)));
        Rules.CancelUninstall(s);
        Assert.False(Rules.CanConfirmUninstall(s, Wednesday.AddHours(48)));
    }

    [Fact]
    public void TypingAndAnswers()
    {
        Assert.True(Rules.TypedMatches("Ich will  frei sein.", "ich will frei sein"));
        Assert.True(Rules.TypedMatches("Ich will meiner Freundin wieder in die Augen schauen können.",
            "ich will meiner freundin wider in die augen schauen koennen"));          // Tippfehler, Umlaut, Satzzeichen
        Assert.True(Rules.TypedMatches("Für meine Gesundheit!", "fur meine gesundheit"));
        Assert.False(Rules.TypedMatches("Ich will frei sein.", "irgendwas anderes"));
        Assert.False(Rules.TypedMatches("Ich will meiner Freundin wieder in die Augen schauen können.", "ich will meiner freundin"));
        Assert.False(Rules.TypedMatches("", ""));
        Assert.Equal("10 Minuten", Rules.FormatDuration(10));
        Assert.Equal("24 Stunden", Rules.FormatDuration(24 * 60));
        Assert.Equal("7 Tage", Rules.FormatDuration(7 * 24 * 60));
        Assert.False(Rules.AnswersValid(new Dictionary<string, string> { ["warum"] = "kurz" }));
        Assert.True(Rules.AnswersValid(new Dictionary<string, string> { ["warum"] = "weil ich es wirklich will", ["_drang"] = "7" }));
    }
}

public class EngineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kb").FullName;
    private readonly FakePlatform _p = new();
    private DateTimeOffset _now = new(2026, 12, 2, 20, 0, 0, TimeSpan.FromHours(1));

    public void Dispose() => Directory.Delete(_dir, true);

    private Engine NewEngine() => new(_dir, _p, () => _now);

    private static readonly Dictionary<string, string> Answers = new() { ["warum"] = "Ein ausführlicher Grund hier" };

    private static Request SetupRequest() => new()
    {
        Command = Command.Setup, Reasons = new() { "Ich will frei sein.", "Ich will Energie haben.", "Ich will ehrlich sein." },
        CooldownMinutes = 24 * 60, WeeklyPauseMinutes = 60,
    };

    [Fact]
    public void FullLifecycle()
    {
        var e = NewEngine();
        var hits = new List<string>();
        e.Blocked += b => hits.Add(b.What);

        e.Tick();
        Assert.False(HostsFile.HasAnyBlock(_p.Hosts)); // vor der Einrichtung keine Sperre
        Assert.True(e.Handle(SetupRequest()).Ok);
        Assert.True(HostsFile.HasAnyBlock(_p.Hosts));
        Assert.True(_p.PoliciesOn);
        Assert.True(e.OnConnection("www.pornsite-example.com"));
        Assert.False(e.OnConnection("wikipedia.org"));

        // Manipulation wird repariert und gezählt
        _p.Hosts = "127.0.0.1 nur-ich\r\n";
        e.Tick();
        Assert.True(HostsFile.HasAnyBlock(_p.Hosts));
        Assert.Contains("Hosts-Datei wurde verändert", hits);

        // Tor wird beendet
        _p.Running.Add((42, "tor"));
        e.Tick();
        Assert.Contains(42, _p.Killed);

        // Pause: Formular nötig, Sperre erst nach 10 Minuten weg, danach wieder da
        Assert.False(e.Handle(new Request { Command = Command.RequestPause, Minutes = 15 }).Ok);
        Assert.True(e.Handle(new Request { Command = Command.RequestPause, Minutes = 15, Answers = Answers }).Ok);
        _now = _now.AddMinutes(11); e.Tick();
        Assert.False(HostsFile.HasAnyBlock(_p.Hosts));
        Assert.False(e.OnConnection("www.pornsite-example.com"));
        var hitsBefore = hits.Count;
        _now = _now.AddMinutes(15); e.Tick();
        Assert.True(HostsFile.HasAnyBlock(_p.Hosts));
        Assert.Equal(hitsBefore, hits.Count); // Ende der Pause ist kein Versuch

        // Deinstallation erst nach Wartezeit
        Assert.True(e.Handle(new Request { Command = Command.RequestUninstall, Answers = Answers }).Ok);
        Assert.False(e.Handle(new Request { Command = Command.ConfirmUninstall, Answers = Answers }).Ok);
        _now = _now.AddHours(24);
        Assert.True(e.Handle(new Request { Command = Command.ConfirmUninstall, Answers = Answers }).Ok);
        Assert.False(HostsFile.HasAnyBlock(_p.Hosts));
        Assert.False(_p.PoliciesOn);
        Assert.Equal("127.0.0.1 nur-ich\r\n", _p.Hosts);

        // Zustand übersteht einen Neustart
        Assert.True(NewEngine().State.UninstallConfirmed);
    }

    [Fact]
    public void OperaVpnIsStoppedAndSwitchedOff()
    {
        var e = NewEngine();
        var hits = new List<string>();
        e.Blocked += b => hits.Add(b.What);
        e.Handle(SetupRequest());
        const string prefs = "{\"browser\":{\"x\":1},\"freedom\":{\"proxy_switcher\":{\"enabled\":true,\"automatic_connection\":true,\"country_code\":\"EU\"}}}";
        _p.Files["gx"] = prefs;
        _p.Files["normal"] = "{\"freedom\":{\"proxy_switcher\":{\"enabled\":false}}}";
        _p.Running.Add((7, "opera"));
        _p.Running.Add((8, "notepad"));
        e.Tick();
        Assert.Contains(7, _p.Killed);
        Assert.DoesNotContain(8, _p.Killed);
        Assert.Contains("Opera-VPN", hits);
        Assert.False(OperaVpn.IsEnabled(_p.Files["gx"]));
        Assert.Contains("\"country_code\":\"EU\"", _p.Files["gx"]);   // Rest bleibt erhalten
        Assert.Contains("\"browser\"", _p.Files["gx"]);
        // Opera ohne VPN darf laufen
        _p.Running.Add((9, "opera"));
        e.Tick();
        Assert.DoesNotContain(9, _p.Killed);
        // VPN an, Opera nicht offen: nur still ausschalten, kein Popup
        hits.Clear();
        _p.Running.Clear();
        _p.Files["gx"] = prefs;
        _now = _now.AddSeconds(31);
        e.Tick();
        Assert.False(OperaVpn.IsEnabled(_p.Files["gx"]));
        Assert.Empty(hits);
    }

    [Fact]
    public void OperaVpnParsingIsRobust()
    {
        Assert.False(OperaVpn.IsEnabled("kaputt{"));
        Assert.False(OperaVpn.IsEnabled("{}"));
        Assert.Null(OperaVpn.Disable("{\"freedom\":{}}"));
        Assert.True(OperaVpn.IsEnabled("{\"freedom\":{\"proxy_switcher\":{\"enabled\":true}}}"));
    }

    [Fact]
    public void AllowlistTakesEffectAfterCooldown()
    {
        var e = NewEngine();
        e.Handle(SetupRequest());
        Assert.True(e.OnConnection("pornsite-example.com"));
        Assert.True(e.Handle(new Request { Command = Command.RequestAllowDomain, Domain = "pornsite-example.com", Answers = Answers }).Ok);
        e.Tick();
        Assert.True(e.OnConnection("pornsite-example.com"));
        _now = _now.AddHours(25); e.Tick();
        Assert.False(e.OnConnection("pornsite-example.com"));
        Assert.DoesNotContain(" pornsite-example.com ", _p.Hosts.Replace("\r\n", " "));
        e.Handle(new Request { Command = Command.RemoveAllowDomain, Domain = "pornsite-example.com" });
        Assert.True(e.OnConnection("pornsite-example.com"));
    }

    private sealed class FakePlatform : IPlatform
    {
        public string Hosts = "127.0.0.1 nur-ich\r\n";
        public bool PoliciesOn;
        public readonly List<(int, string)> Running = new();
        public readonly List<int> Killed = new();
        public string ReadHosts() => Hosts;
        public void WriteHosts(string text) => Hosts = text;
        public void FlushDns() { }
        public void SetBrowserPolicies(bool enabled) => PoliciesOn = enabled;
        public IEnumerable<(int Pid, string Name)> Processes() => Running.ToList();
        public void Kill(int pid) { Killed.Add(pid); Running.RemoveAll(r => r.Item1 == pid); }
        public Task<string?> DownloadAsync(string url) => Task.FromResult<string?>(null);
        public readonly Dictionary<string, string> Files = new();
        public IEnumerable<string> OperaPreferenceFiles() => Files.Keys.ToList();
        public string? ReadFile(string path) => Files.TryGetValue(path, out var t) ? t : null;
        public void WriteFile(string path, string text) => Files[path] = text;
        public string? ReadBundledList(string fileName) =>
            fileName == "stevenblack-porn.txt" ? "0.0.0.0 pornsite-example.com\n0.0.0.0 other-example.net\n" : null;
    }

    [Fact]
    public void GeneralAdNetworksAreNeverBlocked()
    {
        var set = Blocklist.Build(new[] { new[] { "a.twiago.com", "images.taboola.com", "taboola.com", "ads.exoclick.com", "pornhub.com" } }, Array.Empty<string>());
        Assert.False(Blocklist.IsBlocked("a.twiago.com", set));
        Assert.False(Blocklist.IsBlocked("www.taboola.com", set));
        Assert.True(Blocklist.IsBlocked("ads.exoclick.com", set));
        Assert.True(Blocklist.IsBlocked("pornhub.com", set));
    }

    [Fact]
    public void MainstreamTelemetryIsNeverBlocked()
    {
        var set = Blocklist.Build(new[] { new[] { "c.msn.com", "c.de.msn.com", "rad.live.com", "tse1.explicit.bing.net", "bimbolive.com" } }, Array.Empty<string>());
        Assert.False(Blocklist.IsBlocked("c.msn.com", set));
        Assert.False(Blocklist.IsBlocked("c.de.msn.com", set));
        Assert.False(Blocklist.IsBlocked("rad.live.com", set));
        Assert.True(Blocklist.IsBlocked("tse1.explicit.bing.net", set));   // Erwachsenen-Bildersuche bleibt gesperrt
        Assert.True(Blocklist.IsBlocked("bimbolive.com", set));            // endet auf "live.com", ist aber eine andere Domain
    }

    [Fact]
    public void CombineDropsAdDomainsOnlyFromUntrustedLists()
    {
        var trusted = new HashSet<string> { "pornhub.com", "tracker-auf-pornoseite.net" };
        var noisy = new HashSet<string> { "metrics.sephora.com", "2o7.net", "sexcam-ads.com", "echte-pornoseite.com" };
        var ads = new HashSet<string> { "metrics.sephora.com", "2o7.net", "sexcam-ads.com", "tracker-auf-pornoseite.net" };
        var set = Blocklist.Combine(new (bool, ISet<string>)[] { (true, trusted), (false, noisy) }, ads);
        Assert.Contains("pornhub.com", set);
        Assert.Contains("tracker-auf-pornoseite.net", set);   // steht in der vertrauenswürdigen Liste
        Assert.Contains("echte-pornoseite.com", set);         // nicht in der Werbeliste
        Assert.Contains("sexcam-ads.com", set);               // Name klingt nach Porno
        Assert.DoesNotContain("metrics.sephora.com", set);
        Assert.DoesNotContain("2o7.net", set);
    }

    [Fact]
    public void CombineWithoutAdListKeepsEverything()
    {
        var set = Blocklist.Combine(new (bool, ISet<string>)[] { (false, new HashSet<string> { "2o7.net" }) }, null);
        Assert.Contains("2o7.net", set);
    }
}
