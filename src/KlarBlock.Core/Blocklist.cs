using System.Text.RegularExpressions;

namespace KlarBlock.Core;

/// <summary>Liest, kombiniert und prüft Blocklisten.</summary>
public static partial class Blocklist
{
    /// <summary>
    /// Gepflegte, frei lizenzierte Listen (beide MIT-Lizenz, siehe THIRD-PARTY-NOTICES.md).
    /// Trusted = reine Porno-Liste. Nicht vertrauenswürdige Listen enthalten auch allgemeine Werbe- und
    /// Tracking-Domains (z. B. c.msn.com); die werden mit <see cref="AdReference"/> herausgefiltert.
    /// </summary>
    public static readonly (string Name, string Url, string FileName, bool Trusted)[] Sources =
    {
        ("StevenBlack/hosts (porn)", "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/porn-only/hosts", "stevenblack-porn.txt", true),
        ("4skinSkywalker/Anti-Porn-HOSTS-File", "https://raw.githubusercontent.com/4skinSkywalker/Anti-Porn-HOSTS-File/master/HOSTS.txt", "anti-porn-hosts.txt", false),
    };

    /// <summary>
    /// Allgemeine Werbe-, Tracking- und Malware-Liste von StevenBlack (MIT). Wird NICHT gesperrt, sondern nur
    /// als Filter benutzt: Was dort steht, ist Werbung oder Tracking und kein Porno, außer der Name sagt es.
    /// </summary>
    public static readonly (string Name, string Url, string FileName) AdReference =
        ("StevenBlack/hosts (Werbung & Tracking, nur als Filter)", "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts", "stevenblack-ads.txt");

    // Wörter, die praktisch nur bei Erwachsenen-Seiten vorkommen. Ausnahmen per Lookaround, damit
    // z. B. analytics, campaign, youtube, stripe, java, document oder peacock nicht als Porno gelten.
    [GeneratedRegex(@"porn|(?<!s)sex|xxx|fuck|nude|naked|nudi|adult|(?<!you)tube|milf|teen|gay|lesb|hentai|nsfw|escort|erot|fetish|bdsm|(?<!pea)cock|pussy|tits|boob|dick|(?<!c)anal(?!y|og)|slut|whore|hooker|babe|jav(?!a)|xvideo|xnxx|xhamster|hardcore|strip(?!e)|kink|hookup|(?<!do)cum(?!ul)|orgasm|horny|playboy|brazzers|onlyfans|chaturbate|bongacams|livejasmin|cam(?!paign|era|bridge|p|el|bio)|exoclick|exosrv|trafficjunky|juicyads|trafficstars|plugrush|tsyndicate|adxxx|ero-?adv|1girl|1guy|1man|1priest|bitch|ejacul|spank|pant(?:y|ies)|desnud|nackt|fick|titten|muschi|lingerie|upskirt|voyeur|redtube|youporn|eporner|motherless|rule34|e621|fap")]
    private static partial Regex AdultNameRegex();

    /// <summary>True, wenn der Domainname schon nach Erwachsenen-Inhalt klingt.</summary>
    public static bool LooksAdult(string domain) => AdultNameRegex().IsMatch(domain);

    /// <summary>
    /// Führt die Listen zusammen. Einträge aus nicht vertrauenswürdigen Listen fallen weg, wenn sie selbst oder
    /// eine übergeordnete Domain (z. B. 2o7.net für xyz.112.2o7.net) in der allgemeinen Werbe-/Tracking-Liste
    /// stehen und der Name nicht nach Porno klingt.
    /// </summary>
    public static HashSet<string> Combine(IEnumerable<(bool Trusted, ISet<string> Domains)> lists, ISet<string>? adDomains)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (trusted, domains) in lists)
        {
            foreach (var d in domains)
            {
                if (trusted || adDomains is null || !IsBlocked(d, adDomains) || LooksAdult(d)) result.Add(d);
            }
        }
        return result;
    }

    /// <summary>Tor, Zensur-Umgehung, Web-Proxys und DNS-over-HTTPS-Server.</summary>
    public static readonly string[] BypassDomains =
    {
        "torproject.org", "www.torproject.org", "dist.torproject.org", "archive.torproject.org",
        "bridges.torproject.org", "tb-manual.torproject.org", "support.torproject.org",
        "community.torproject.org", "gettor.torproject.org", "blog.torproject.org", "forum.torproject.org",
        "aus1.torproject.org", "aus2.torproject.org", "torbrowser.de", "tor.eff.org",
        "psiphon.ca", "psiphon3.com", "ultrasurf.us", "getlantern.org",
        "hide.me", "hidester.com", "croxyproxy.com", "croxyproxy.rocks", "kproxy.com", "proxysite.com",
        "4everproxy.com", "hidemyass.com", "proxyium.com", "blockaway.net", "plainproxies.com", "proxyscrape.com",
        // Eingebautes VPN von Opera / Opera GX (SurfEasy) und Opera-Turbo-Proxy.
        // Ohne diese Server bekommt der Browser keine VPN-Zugangsdaten und verbindet nicht.
        "api.sec-tunnel.com", "api2.sec-tunnel.com", "api.surfeasy.com", "api2.surfeasy.com",
        "opera-proxy.net", "sitecheck2.opera.com", "opera-mini.net",
        "eu0.sec-tunnel.com", "eu1.sec-tunnel.com", "eu2.sec-tunnel.com", "eu3.sec-tunnel.com",
        "am0.sec-tunnel.com", "am1.sec-tunnel.com", "as0.sec-tunnel.com", "as1.sec-tunnel.com",
        "de0.sec-tunnel.com", "de1.sec-tunnel.com", "nl0.sec-tunnel.com", "us0.sec-tunnel.com",
        "dns.google", "dns.google.com", "cloudflare-dns.com", "chrome.cloudflare-dns.com",
        "mozilla.cloudflare-dns.com", "one.one.one.one", "dns.quad9.net", "doh.opendns.com",
        "doh.cleanbrowsing.org", "dns.adguard.com", "dns.adguard-dns.com",
    };

    /// <summary>Programme, die sofort beendet werden (ohne .exe, Kleinschreibung).</summary>
    public static readonly HashSet<string> BlockedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "tor", "obfs4proxy", "lyrebird", "snowflake-client", "conjure-client",
        "psiphon3", "psiphon", "lantern", "ultrasurf",
    };

    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost", "localhost.localdomain", "local", "broadcasthost", "0.0.0.0", "ip6-localhost", "ip6-loopback",
    };

    [GeneratedRegex(@"^(?=.{1,253}$)([a-z0-9_](?:[a-z0-9_-]{0,61}[a-z0-9_])?\.)+[a-z0-9-]{2,63}$")]
    private static partial Regex DomainRegex();

    [GeneratedRegex(@"^[\d.:a-f]+$")]
    private static partial Regex IpRegex();

    /// <summary>Liest Listen im Hosts-Format ("0.0.0.0 domain") oder als reine Domainliste.</summary>
    public static HashSet<string> Parse(string text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#', 2)[0].Trim().ToLowerInvariant();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var candidates = parts.Length > 1 && IpRegex().IsMatch(parts[0]) ? parts.Skip(1) : parts.Take(1);
            foreach (var c in candidates)
            {
                var d = NormalizeDomain(c);
                if (d is not null) result.Add(d);
            }
        }
        return result;
    }

    /// <summary>Gibt die Domain in Kleinschreibung zurück oder null, wenn sie ungültig ist.</summary>
    public static string? NormalizeDomain(string input)
    {
        var d = input.Trim().Trim('.').ToLowerInvariant();
        if (d.StartsWith("http://")) d = d[7..];
        if (d.StartsWith("https://")) d = d[8..];
        d = d.Split('/', 2)[0].Split(':', 2)[0];
        if (Skip.Contains(d) || !DomainRegex().IsMatch(d)) return null;
        return d;
    }

    /// <summary>
    /// Allgemeine Werbe- und Empfehlungsnetzwerke, die auf ganz normalen Seiten laufen.
    /// Einzelne Listen sperren Teile davon; das löst sonst auf harmlosen Seiten das Popup aus.
    /// Reine Porno-Werbenetzwerke (z. B. exoclick, trafficjunky) bleiben gesperrt.
    /// </summary>
    public static readonly string[] NeverBlock =
    {
        "twiago.com", "adform.net", "taboola.com", "outbrain.com", "adnxs.com", "criteo.com",
        "adition.com", "doubleclick.net", "googlesyndication.com", "smartadserver.com", "yieldlab.net",
        "plista.com", "ligatus.com", "stroeerdigitalmedia.de",
    };

    /// <summary>
    /// Große Dienste, deren Werbe- und Telemetrie-Server Windows und Browser von selbst aufrufen
    /// (z. B. c.msn.com beim Start von Edge). Dort liegen keine Pornoseiten, also nie sperren.
    /// Absichtlich nicht dabei: bing.net (explicit.bing.net liefert die Erwachsenen-Bildersuche).
    /// </summary>
    public static readonly string[] MainstreamServices =
    {
        "msn.com", "live.com", "microsoft.com", "microsoftonline.com", "office.com", "office.net", "windows.com",
        "windows.net", "windowsupdate.com", "bing.com", "skype.com", "xbox.com", "msftconnecttest.com",
        "apple.com", "icloud.com", "google.com", "googleapis.com", "gstatic.com", "yahoo.com",
        "mozilla.org", "mozilla.net", "adobe.com", "amazon.com", "amazon.de",
    };

    /// <summary>True, wenn die Domain zu <see cref="NeverBlock"/> oder <see cref="MainstreamServices"/> gehört.</summary>
    public static bool IsNeverBlocked(string domain) =>
        NeverBlock.Concat(MainstreamServices).Any(n => domain == n || domain.EndsWith("." + n, StringComparison.Ordinal));

    /// <summary>Kombiniert heruntergeladene Listen, Umgehungs-Domains und www-Varianten, ohne Freigaben.</summary>
    public static HashSet<string> Build(IEnumerable<IEnumerable<string>> lists, IEnumerable<string> allowlist)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in lists) all.UnionWith(list);
        all.RemoveWhere(IsNeverBlocked);
        all.UnionWith(BypassDomains);
        foreach (var d in all.ToList())
        {
            if (!d.StartsWith("www.") && d.Count(ch => ch == '.') == 1) all.Add("www." + d);
        }
        foreach (var a in allowlist)
        {
            all.Remove(a);
            all.Remove("www." + a);
        }
        return all;
    }

    /// <summary>True, wenn der Host oder eine übergeordnete Domain gesperrt ist.</summary>
    public static bool IsBlocked(string host, ISet<string> domains) => FindEntry(host, domains) is not null;

    /// <summary>Der Listeneintrag, der den Host sperrt (der Host selbst oder eine übergeordnete Domain), sonst null.</summary>
    public static string? FindEntry(string host, ISet<string> domains)
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (domains.Contains(host)) return host;
        var parts = host.Split('.');
        for (var i = 1; i < parts.Length - 1; i++)
        {
            var parent = string.Join('.', parts[i..]);
            if (domains.Contains(parent)) return parent;
        }
        return null;
    }

    /// <summary>
    /// Eindeutige Pornoseite: steht (auch über eine übergeordnete Domain) in einer vertrauenswürdigen Porno-Liste
    /// oder der Name klingt nach Erwachsenen-Inhalt. Solche Seiten lassen sich nicht freigeben.
    /// </summary>
    public static bool IsDefinitelyPorn(string domain, ISet<string> trusted) =>
        LooksAdult(domain) || IsBlocked(domain, trusted);
}
