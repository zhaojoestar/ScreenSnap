using Microsoft.Win32;
using Xunit;

namespace ScreenSnap.Tests;

public class AutoStartManagerTests
{
    private const string TestKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string TestValueName = "ScreenSnap_Test";

    [Fact]
    public void Enabled_ReturnsFalse_WhenKeyDoesNotExist()
    {
        using var runKey = Registry.CurrentUser.OpenSubKey(TestKey, writable: true);
        runKey?.DeleteValue(TestValueName, throwOnMissingValue: false);

        var sut = new AutoStartManager(TestValueName);
        Assert.False(sut.Enabled);
    }

    [Fact]
    public void SetEnabled_WritesAndRemovesRegistryValue()
    {
        var sut = new AutoStartManager(TestValueName);

        sut.SetEnabled(true, @"C:\Test\ScreenSnap.exe");
        Assert.True(sut.Enabled);

        sut.SetEnabled(false);
        Assert.False(sut.Enabled);
    }

    [Fact]
    public void SetEnabled_WithTrue_WritesCorrectPath()
    {
        var sut = new AutoStartManager(TestValueName);
        var exePath = @"D:\Apps\ScreenSnap\ScreenSnap.exe";

        sut.SetEnabled(true, exePath);

        using var runKey = Registry.CurrentUser.OpenSubKey(TestKey);
        var value = runKey?.GetValue(TestValueName) as string;
        Assert.Equal(exePath, value);

        sut.SetEnabled(false);
    }
}
