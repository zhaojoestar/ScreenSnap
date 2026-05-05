using Microsoft.Win32;

namespace ScreenSnap;

public class AutoStartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _valueName;

    public AutoStartManager(string? valueName = null)
    {
        _valueName = valueName ?? "ScreenSnap";
    }

    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(_valueName) is not null;
        }
    }

    public void SetEnabled(bool enable, string? exePath = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key is null)
            throw new InvalidOperationException("Cannot open Run registry key");

        if (enable)
        {
            var path = exePath ?? Environment.ProcessPath!;
            key.SetValue(_valueName, path);
        }
        else
        {
            key.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }
}
