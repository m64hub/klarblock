using System.Text.Json;
using System.Text.Json.Nodes;

namespace KlarBlock.Core;

/// <summary>
/// Das eingebaute VPN von Opera / Opera GX ist ein Proxy im Browser und läuft an der Hosts-Datei vorbei.
/// Der Schalter steht in der Profildatei "Preferences" unter freedom.proxy_switcher.enabled.
/// </summary>
public static class OperaVpn
{
    public const string ProcessName = "opera";

    public static bool IsEnabled(string preferencesJson)
    {
        try
        {
            var root = JsonNode.Parse(preferencesJson);
            return root?["freedom"]?["proxy_switcher"]?["enabled"]?.GetValue<bool>() == true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Gibt die Datei mit ausgeschaltetem VPN zurück (alles andere bleibt), oder null, wenn nichts zu tun ist.</summary>
    public static string? Disable(string preferencesJson)
    {
        try
        {
            if (JsonNode.Parse(preferencesJson) is not JsonObject root) return null;
            if (root["freedom"]?["proxy_switcher"] is not JsonObject ps) return null;
            if (ps["enabled"]?.GetValue<bool>() != true) return null;
            ps["enabled"] = false;
            ps["automatic_connection"] = false;
            return root.ToJsonString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
