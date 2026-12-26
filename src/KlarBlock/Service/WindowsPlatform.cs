using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using KlarBlock.Core;
using Microsoft.Win32;

namespace KlarBlock.Service;

/// <summary>Windows-Umsetzung von <see cref="IPlatform"/>. Läuft im Dienst mit SYSTEM-Rechten.</summary>
internal sealed class WindowsPlatform : IPlatform
{
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("KlarBlock/2.0");
        return c;
    }

    // Browser-Richtlinien: sicheres DNS (DoH) aus, Tor-Fenster in Brave aus.
    private static readonly (string Key, string Name, object Value)[] Policies =
    {
        (@"SOFTWARE\Policies\Google\Chrome", "DnsOverHttpsMode", "off"),
        (@"SOFTWARE\Policies\Microsoft\Edge", "DnsOverHttpsMode", "off"),
        (@"SOFTWARE\Policies\BraveSoftware\Brave", "DnsOverHttpsMode", "off"),
        (@"SOFTWARE\Policies\BraveSoftware\Brave", "TorDisabled", 1),
        (@"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS", "Enabled", 0),
        (@"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS", "Locked", 1),
    };

    public string ReadHosts()
    {
        try { return File.ReadAllText(Paths.HostsFile); }
        catch (FileNotFoundException) { return ""; }
    }

    public void WriteHosts(string text)
    {
        var path = Paths.HostsFile;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    var attr = File.GetAttributes(path);
                    if (attr.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
                }
                File.WriteAllText(path, text, new UTF8Encoding(false));
                return;
            }
            catch (IOException) when (attempt < 5) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (attempt < 5) { Thread.Sleep(500); }
        }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern uint DnsFlushResolverCache();

    public void FlushDns()
    {
        try { DnsFlushResolverCache(); } catch (Exception) { /* nicht kritisch */ }
    }

    public void SetBrowserPolicies(bool enabled)
    {
        foreach (var (key, name, value) in Policies)
        {
            try
            {
                if (enabled)
                {
                    using var k = Registry.LocalMachine.CreateSubKey(key, writable: true);
                    var kind = value is int ? RegistryValueKind.DWord : RegistryValueKind.String;
                    if (!Equals(k.GetValue(name), value)) k.SetValue(name, value, kind);
                }
                else
                {
                    using var k = Registry.LocalMachine.OpenSubKey(key, writable: true);
                    k?.DeleteValue(name, throwOnMissingValue: false);
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
        }
    }

    public IEnumerable<(int Pid, string Name)> Processes()
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p) yield return (p.Id, p.ProcessName);
        }
    }

    public void Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            p.WaitForExit(3000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public IEnumerable<string> OperaPreferenceFiles()
    {
        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "Users");
        IEnumerable<string> userDirs;
        try { userDirs = Directory.EnumerateDirectories(users); } catch (Exception) { yield break; }
        foreach (var user in userDirs)
        {
            var operaRoot = Path.Combine(user, "AppData", "Roaming", "Opera Software");
            if (!Directory.Exists(operaRoot)) continue;
            List<string> found = new();
            try
            {
                foreach (var profile in Directory.EnumerateDirectories(operaRoot))
                {
                    found.Add(Path.Combine(profile, "Preferences"));
                    var side = Path.Combine(profile, "_side_profiles");
                    if (Directory.Exists(side))
                        found.AddRange(Directory.EnumerateDirectories(side).Select(d => Path.Combine(d, "Preferences")));
                }
            }
            catch (Exception) { }
            foreach (var f in found.Where(File.Exists)) yield return f;
        }
    }

    public string? ReadFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            return r.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void WriteFile(string path, string text)
    {
        try { File.WriteAllText(path, text, new UTF8Encoding(false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public async Task<string?> DownloadAsync(string url)
    {
        try { return await Http.GetStringAsync(url); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    public string? ReadBundledList(string fileName)
    {
        var path = Path.Combine(Paths.InstallDir, "lists", fileName);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}
