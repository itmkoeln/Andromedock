using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Speichert das Spielbild so, wie es im Fenster steht, ohne Rahmen, Mauszeiger und Bedienleiste.</summary>
internal static class Screenshot
{
    public static Task SaveAsync(nint window, string path) => Task.Run(async () =>
    {
        var taken = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        BitmapSource picture;
        using (var capture = new WindowCapture())
        {
            capture.Start(window, WindowCapture.CropOf(window), (texture, crop) =>
            {
                if (taken.Task.IsCompleted) return;
                int row = (int)texture.Description.Width * 4;
                byte[] data = capture.Read(texture);
                var whole = BitmapSource.Create((int)texture.Description.Width, (int)texture.Description.Height, 96, 96, PixelFormats.Bgr32, null, data, row);
                var part = new CroppedBitmap(whole, new System.Windows.Int32Rect(crop.Left, crop.Top, crop.Width, crop.Height));
                part.Freeze();
                taken.TrySetResult(part);
            });
            try { picture = await taken.Task.WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (TimeoutException) { throw new IOException(capture.Error ?? T("Es kam kein Bild an.")); }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        await using var file = File.Create(path);
        encoder.Save(file);
    });
}
