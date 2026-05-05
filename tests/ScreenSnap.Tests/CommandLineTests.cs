using Xunit;

namespace ScreenSnap.Tests;

public class CommandLineTests
{
    [Fact]
    public void Parse_NoArgs_ReturnsUnknownCommand()
    {
        var result = CommandLine.Parse([]);
        Assert.Equal(PipeCommandType.Unknown, result.Command);
    }

    [Fact]
    public void Parse_ScreenshotFlag_ReturnsScreenshotNoPath()
    {
        var result = CommandLine.Parse(["/screenshot"]);
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Null(result.CustomPath);
    }

    [Fact]
    public void Parse_ScreenshotWithPath_ReturnsScreenshotWithCustomPath()
    {
        var result = CommandLine.Parse(["/screenshot", "D:\\MyScreenshots"]);
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Equal("D:\\MyScreenshots", result.CustomPath);
    }

    [Fact]
    public void Parse_ExitFlag_ReturnsExit()
    {
        var result = CommandLine.Parse(["/exit"]);
        Assert.Equal(PipeCommandType.Exit, result.Command);
    }

    [Fact]
    public void Parse_UnknownFlag_ReturnsUnknown()
    {
        var result = CommandLine.Parse(["/foobar"]);
        Assert.Equal(PipeCommandType.Unknown, result.Command);
    }

    [Fact]
    public void Parse_CaseInsensitive()
    {
        var result = CommandLine.Parse(["/SCREENSHOT"]);
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
    }
}
