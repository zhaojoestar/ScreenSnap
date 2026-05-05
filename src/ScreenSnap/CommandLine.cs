namespace ScreenSnap;

public static class CommandLine
{
    public static ParsedArgs Parse(string[] args)
    {
        if (args.Length == 0)
            return new ParsedArgs(PipeCommandType.Unknown, null);

        var command = args[0].ToLowerInvariant();
        var rest = args.Length > 1 ? args[1..] : [];

        return command switch
        {
            "/screenshot" => ParseScreenshot(rest),
            "/exit" => new ParsedArgs(PipeCommandType.Exit, null),
            _ => new ParsedArgs(PipeCommandType.Unknown, null)
        };
    }

    private static ParsedArgs ParseScreenshot(string[] rest)
    {
        var customPath = rest.Length > 0 ? rest[0] : null;
        return new ParsedArgs(PipeCommandType.Screenshot, customPath);
    }
}
