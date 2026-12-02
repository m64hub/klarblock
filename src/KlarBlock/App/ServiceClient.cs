using System.IO.Pipes;
using System.Text;
using KlarBlock.Core;

namespace KlarBlock.App;

/// <summary>Spricht mit dem Dienst über Named Pipes.</summary>
internal static class ServiceClient
{
    public static Response Send(Request request)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Protocol.ControlPipe, PipeDirection.InOut);
            pipe.Connect(3000);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            writer.WriteLine(Protocol.Serialize(request));
            var line = reader.ReadLine();
            return (line is null ? null : Protocol.Deserialize<Response>(line))
                   ?? Response.Fail("Keine Antwort vom KlarBlock-Dienst.");
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return Response.Fail("Der KlarBlock-Dienst läuft nicht. Starte den PC neu oder installiere KlarBlock erneut.");
        }
    }

    public static StatusInfo? Status() => Send(new Request { Command = Command.Status }).Status;

    /// <summary>Hört dauerhaft auf Meldungen des Dienstes und verbindet sich bei Bedarf neu.</summary>
    public static void ListenForEvents(Action<BlockedEvent> onEvent, CancellationToken stop)
    {
        var thread = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeClientStream(".", Protocol.EventPipe, PipeDirection.InOut);
                    pipe.Connect(5000);
                    using var reader = new StreamReader(pipe, Encoding.UTF8);
                    while (!stop.IsCancellationRequested && reader.ReadLine() is { } line)
                    {
                        var e = Protocol.Deserialize<BlockedEvent>(line);
                        if (e is not null) onEvent(e);
                    }
                }
                catch (Exception) { }
                stop.WaitHandle.WaitOne(3000);
            }
        }) { IsBackground = true, Name = "KlarBlock events" };
        thread.Start();
    }
}
