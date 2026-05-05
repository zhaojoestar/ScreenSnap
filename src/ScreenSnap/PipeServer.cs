using System.IO.Pipes;

namespace ScreenSnap;

public class PipeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private readonly Action<string?> _onScreenshot;
    private readonly Action _onExit;

    public PipeServer(
        string pipeName = "ScreenSnap",
        Action<string?>? onScreenshot = null,
        Action? onExit = null)
    {
        _pipeName = pipeName;
        _onScreenshot = onScreenshot ?? (_ => { });
        _onExit = onExit ?? (() => { });
    }

    public static ParsedArgs ParsePipeCommand(string line)
    {
        var trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return new ParsedArgs(PipeCommandType.Unknown, null);

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();

        return command switch
        {
            "screenshot" => new ParsedArgs(
                PipeCommandType.Screenshot,
                parts.Length > 1 ? parts[1] : null),
            "exit" => new ParsedArgs(PipeCommandType.Exit, null),
            _ => new ParsedArgs(PipeCommandType.Unknown, null)
        };
    }

    public void Start()
    {
        ThreadPool.QueueUserWorkItem(_ => RunLoop());
    }

    public bool TryConnectAsClient(ParsedArgs args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
            client.Connect(500);

            using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, leaveOpen: true);

            var command = args switch
            {
                { Command: PipeCommandType.Screenshot, CustomPath: not null }
                    => $"screenshot {args.CustomPath}",
                { Command: PipeCommandType.Screenshot }
                    => "screenshot",
                { Command: PipeCommandType.Exit }
                    => "exit",
                _ => null
            };

            if (command is null)
                return false;

            writer.WriteLine(command);
            var response = reader.ReadLine();
            return response is not null && response.StartsWith("OK");
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private void RunLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                server.WaitForConnection();

                using var reader = new StreamReader(server);
                using var writer = new StreamWriter(server) { AutoFlush = true };

                var line = reader.ReadLine();
                if (line is null) continue;

                var parsed = ParsePipeCommand(line);

                switch (parsed.Command)
                {
                    case PipeCommandType.Screenshot:
                        _onScreenshot(parsed.CustomPath);
                        writer.WriteLine("OK");
                        break;
                    case PipeCommandType.Exit:
                        writer.WriteLine("OK");
                        _onExit();
                        return;
                    default:
                        writer.WriteLine("ERROR:Unknown command");
                        break;
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
