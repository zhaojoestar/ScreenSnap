using Xunit;

namespace ScreenSnap.Tests;

public class FileManagerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FileManager _sut;

    public FileManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ScreenSnap_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _sut = new FileManager(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void GetSavePath_ReturnsTimestampedPngInSaveDirectory()
    {
        var (path, _) = _sut.GetSavePath(displayIndex: 0, deviceName: "\\\\.\\DISPLAY1");

        Assert.StartsWith(_tempDir, path);
        Assert.EndsWith(".png", path);
        var fileName = Path.GetFileName(path);
        Assert.Contains("_Display1", fileName);
    }

    [Fact]
    public async Task SavePngAsync_WritesFileToDisk()
    {
        using var bitmap = new System.Drawing.Bitmap(10, 10);
        using var g = System.Drawing.Graphics.FromImage(bitmap);
        g.Clear(System.Drawing.Color.Red);

        var (path, _) = _sut.GetSavePath(displayIndex: 0, deviceName: "\\\\.\\DISPLAY1");
        var size = await _sut.SavePngAsync(bitmap, path);

        Assert.True(File.Exists(path));
        Assert.True(size > 0);
    }
}
