using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;

namespace Daybook;

internal sealed class McpService : IDisposable
{
    readonly CancellationTokenSource lifetime = new();
    readonly NoteArchive archive;
    readonly Task listener;

    internal McpService(string folder, Action<Exception> report)
    {
        archive = new NoteArchive(folder);
        var first = OpenPipe();
        listener = Listen(first, report, lifetime.Token);
    }

    static NamedPipeServerStream OpenPipe() => new(McpEndpoint.PipeName, PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    async Task Listen(NamedPipeServerStream waiting, Action<Exception> report, CancellationToken token)
    {
        try
        {
            while (true)
            {
                await waiting.WaitForConnectionAsync(token).ConfigureAwait(false);
                var connected = waiting;
                waiting = OpenPipe();
                _ = Serve(connected, report, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { report(ex); }
        finally { waiting.Dispose(); }
    }

    async Task Serve(NamedPipeServerStream pipe, Action<Exception> report, CancellationToken token)
    {
        using (pipe)
        using (token.Register(pipe.Dispose))
        try
        {
            var options = new McpServerOptions
            {
                ToolCollection = [
                    McpServerTool.Create(archive.ListNoteDates),
                    McpServerTool.Create(archive.ReadNotes)
                ]
            };
            await using var server = McpServer.Create(new StreamServerTransport(pipe, pipe), options);
            await server.RunAsync(token).ConfigureAwait(false);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (IOException) { } // Client disconnected.
        catch (Exception ex) { report(ex); }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        listener.GetAwaiter().GetResult();
        lifetime.Dispose();
    }
}
