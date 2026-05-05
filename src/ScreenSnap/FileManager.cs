using System.Drawing;
using System.Drawing.Imaging;

namespace ScreenSnap;

public class FileManager
{
    private readonly string _saveDirectory;

    public FileManager(string? saveDirectory = null)
    {
        _saveDirectory = saveDirectory
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ScreenSnap");
    }

    public (string Path, DateTime Timestamp) GetSavePath(int displayIndex, string deviceName)
    {
        Directory.CreateDirectory(_saveDirectory);

        var timestamp = DateTime.Now;
        var displayName = $"Display{displayIndex + 1}";
        var fileName = $"{timestamp:yyyy-MM-dd_HH-mm-ss}_{displayName}.png";
        var fullPath = Path.Combine(_saveDirectory, fileName);

        return (fullPath, timestamp);
    }

    public async Task<long> SavePngAsync(Bitmap bitmap, string path)
    {
        await Task.Run(() =>
        {
            bitmap.Save(path, ImageFormat.Png);
        });
        return new FileInfo(path).Length;
    }
}
