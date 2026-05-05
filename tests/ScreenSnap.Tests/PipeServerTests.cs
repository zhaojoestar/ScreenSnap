using System.IO.Pipes;
using Xunit;

namespace ScreenSnap.Tests;

public class PipeServerTests
{
    [Fact]
    public void ParsePipeCommand_Screenshot_ReturnsScreenshot()
    {
        var result = PipeServer.ParsePipeCommand("screenshot");
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Null(result.CustomPath);
    }

    [Fact]
    public void ParsePipeCommand_ScreenshotWithPath_ReturnsScreenshotWithPath()
    {
        var result = PipeServer.ParsePipeCommand("screenshot C:\\temp");
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Equal("C:\\temp", result.CustomPath);
    }

    [Fact]
    public void ParsePipeCommand_Exit_ReturnsExit()
    {
        var result = PipeServer.ParsePipeCommand("exit");
        Assert.Equal(PipeCommandType.Exit, result.Command);
    }

    [Fact]
    public void ParsePipeCommand_WhitespaceTrimmed()
    {
        var result = PipeServer.ParsePipeCommand("  screenshot  D:\\path  ");
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Equal("D:\\path", result.CustomPath);
    }

    [Fact]
    public void ParsePipeCommand_Empty_ReturnsUnknown()
    {
        var result = PipeServer.ParsePipeCommand("");
        Assert.Equal(PipeCommandType.Unknown, result.Command);
    }

    [Fact]
    public async Task PipeServer_AcceptsConnectionAndResponds()
    {
        var pipeName = $"ScreenSnap_Test_{Guid.NewGuid():N}";
        using var server = new PipeServer(pipeName);
        server.Start();
        await Task.Delay(100); // Let server start listening

        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        await client.ConnectAsync(1000);

        string? response;
        using (var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true })
        using (var reader = new StreamReader(client, leaveOpen: true))
        {
            await writer.WriteLineAsync("exit");
            response = await reader.ReadLineAsync();
        }

        Assert.Equal("OK", response);
    }
}
