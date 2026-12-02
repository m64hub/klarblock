using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using KlarBlock.Core;
using Microsoft.Extensions.Hosting;

namespace KlarBlock.Service;

/// <summary>
/// Der Windows-Dienst. Setzt die Sperre durch, erkennt Aufrufe gesperrter Seiten
/// und meldet sie an die Tray-App des angemeldeten Benutzers.
/// </summary>
internal sealed class BlockerService : BackgroundService
{
    private Engine _engine = null!;
    private readonly List<StreamWriter> _eventClients = new();

    private static readonly byte[] BlockPage = Encoding.UTF8.GetBytes(
        "<!doctype html><meta charset=utf-8><title>Gesperrt</title>" +
        "<body style='font-family:Segoe UI,sans-serif;background:#101418;color:#eee;text-align:center;padding-top:15vh'>" +
        "<h1>Diese Seite ist gesperrt.</h1><p>Du hast KlarBlock aus gutem Grund installiert.</p></body>");

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        SecureDataDir();
        _engine = new Engine(Paths.DataDir, new WindowsPlatform());
        _engine.Blocked += Broadcast;

        var tasks = new List<Task>
        {
            ListenAsync(80, isHttp: true, stop),
            ListenAsync(443, isHttp: false, stop),
            ControlLoopAsync(stop),
            EventLoopAsync(stop),
        };

        while (!stop.IsCancellationRequested)
        {
            try
            {
                _engine.Tick();
                if (_engine.ListsDue) await _engine.UpdateListsAsync();
            }
            catch (Exception) { /* nie den Dienst sterben lassen */ }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stop); } catch (TaskCanceledException) { }
        }
        await Task.WhenAll(tasks.Select(t => t.ContinueWith(_ => { })));
    }

    /// <summary>Datenordner: nur SYSTEM und Administratoren dürfen schreiben, Benutzer nur lesen.</summary>
    private static void SecureDataDir()
    {
        var dir = Directory.CreateDirectory(Paths.DataDir);
        try
        {
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(sec);
        }
        catch (Exception) { }
    }

    // ------------------------------------------------------------------ Umgeleitete Verbindungen

    private async Task ListenAsync(int port, bool isHttp, CancellationToken stop)
    {
        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start(100);
        }
        catch (SocketException)
        {
            return; // Port belegt: Sperre wirkt trotzdem, nur ohne Popup über diesen Port
        }
        using var reg = stop.Register(listener.Stop);
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop); }
            catch (Exception) { break; }
            _ = HandleConnectionAsync(client, isHttp);
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, bool isHttp)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var buf = new byte[8192];
                var n = await stream.ReadAsync(buf, cts.Token);
                var host = isHttp ? TrafficParser.ParseHttpHost(buf.AsSpan(0, n)) : TrafficParser.ParseSni(buf.AsSpan(0, n));
                _engine.OnConnection(host); // vor der Antwort, damit der Versuch sofort gezählt ist
                if (isHttp)
                {
                    var header = Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 403 Forbidden\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {BlockPage.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header, cts.Token);
                    await stream.WriteAsync(BlockPage, cts.Token);
                }
            }
            catch (Exception) { }
        }
    }

    // ------------------------------------------------------------------ Pipes zur Tray-App

    private static PipeSecurity PipeAcl()
    {
        var sec = new PipeSecurity();
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return sec;
    }

    private static NamedPipeServerStream CreatePipe(string name) =>
        NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, PipeAcl());

    private async Task ControlLoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var pipe = CreatePipe(Protocol.ControlPipe);
            try
            {
                await pipe.WaitForConnectionAsync(stop);
                _ = ServeControlAsync(pipe);
            }
            catch (Exception)
            {
                await pipe.DisposeAsync();
                if (!stop.IsCancellationRequested) await Task.Delay(500, CancellationToken.None);
            }
        }
    }

    private async Task ServeControlAsync(NamedPipeServerStream pipe)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
                var request = line is null ? null : Protocol.Deserialize<Request>(line);
                var response = request is null ? Response.Fail("Ungültige Anfrage.") : _engine.Handle(request);
                await writer.WriteLineAsync(Protocol.Serialize(response));
            }
            catch (Exception) { }
        }
    }

    private async Task EventLoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var pipe = CreatePipe(Protocol.EventPipe);
            try
            {
                await pipe.WaitForConnectionAsync(stop);
                lock (_eventClients)
                    _eventClients.Add(new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true });
            }
            catch (Exception)
            {
                await pipe.DisposeAsync();
                if (!stop.IsCancellationRequested) await Task.Delay(500, CancellationToken.None);
            }
        }
    }

    private void Broadcast(BlockedEvent e)
    {
        var line = Protocol.Serialize(e);
        _ = Task.Run(async () =>
        {
            List<StreamWriter> clients;
            lock (_eventClients) clients = _eventClients.ToList();
            foreach (var w in clients)
            {
                try { await w.WriteLineAsync(line).WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception)
                {
                    lock (_eventClients) _eventClients.Remove(w);
                    try { w.Dispose(); } catch (Exception) { }
                }
            }
        });
    }
}
