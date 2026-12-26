using System.Text;
using System.Text.RegularExpressions;

namespace KlarBlock.Core;

/// <summary>Schreibt und prüft den KlarBlock-Abschnitt in der Windows-Hosts-Datei.</summary>
public static partial class HostsFile
{
    public const string MarkBegin = "# >>> KlarBlock BEGIN (nicht von Hand aendern) >>>";
    public const string MarkEnd = "# <<< KlarBlock END <<<";
    public const string RedirectIp = "127.0.0.1";

    /// <summary>Mehrere Domains pro Zeile: Windows verarbeitet große Hosts-Dateien so deutlich schneller.</summary>
    public const int DomainsPerLine = 9;

    [GeneratedRegex(@"# >>> KlarBlock BEGIN.*?# <<< KlarBlock END <<<\r?\n?", RegexOptions.Singleline)]
    private static partial Regex BlockRegex();

    public static string RenderBlock(IEnumerable<string> domains)
    {
        var ordered = domains.OrderBy(d => d, StringComparer.Ordinal).ToArray();
        var sb = new StringBuilder();
        sb.Append(MarkBegin).Append("\r\n");
        sb.Append("# ").Append(ordered.Length).Append(" Domains\r\n");
        for (var i = 0; i < ordered.Length; i += DomainsPerLine)
        {
            sb.Append(RedirectIp).Append(' ')
              .Append(string.Join(' ', ordered.Skip(i).Take(DomainsPerLine)))
              .Append("\r\n");
        }
        sb.Append(MarkEnd).Append("\r\n");
        return sb.ToString();
    }

    public static string Strip(string text) => BlockRegex().Replace(text, "");

    /// <summary>Ersetzt den KlarBlock-Abschnitt und lässt alle anderen Einträge unverändert.</summary>
    public static string WithBlock(string hostsText, string block)
    {
        var rest = Strip(hostsText).TrimEnd('\r', '\n');
        return (rest.Length > 0 ? rest + "\r\n\r\n" : "") + block;
    }

    public static string WithoutBlock(string hostsText)
    {
        var rest = Strip(hostsText).TrimEnd('\r', '\n');
        return rest.Length > 0 ? rest + "\r\n" : "";
    }

    public static bool ContainsBlock(string hostsText, string block) =>
        Normalize(hostsText).Contains(Normalize(block), StringComparison.Ordinal);

    public static bool HasAnyBlock(string hostsText) => hostsText.Contains(MarkBegin, StringComparison.Ordinal);

    private static string Normalize(string s) => s.Replace("\r\n", "\n");
}
