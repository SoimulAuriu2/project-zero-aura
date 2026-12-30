using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Personalization.Helpers;

namespace ZeroAura.Personalization.ViewModels;

/// <summary>A video wallpaper in the gallery, with the .jpg of the same name as its picture.</summary>
public sealed class LiveWallpaperItem : ObservableObject
{
    private static readonly string[] Extensions = { ".mp4", ".m4v", ".mov", ".wmv" };
    private BitmapImage? _thumbnail;
    private bool _isSelected;

    public LiveWallpaperItem(string path, bool isMine) { Path = path; IsMine = isMine; }

    public static bool IsVideo(string path) => Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    public static string PosterFor(string video) => System.IO.Path.ChangeExtension(video, ".jpg");

    public string Path { get; }
    public bool IsMine { get; }
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Source => IsMine ? "Your video" : "Included";
    public string PosterPath => PosterFor(Path);
    public BitmapImage? Thumbnail => _thumbnail ??= AssetLocator.LoadBitmap(PosterPath, 360);
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }

    public void UnloadThumbnail()
    {
        if (_thumbnail == null) return;
        _thumbnail = null;
        OnPropertyChanged(nameof(Thumbnail));
    }

    /// <summary>Takes a frame for the gallery and the reveal. Throws when Windows cannot play the video.</summary>
    public static async Task SavePosterAsync(string video)
    {
        var player = new MediaPlayer { IsMuted = true, ScrubbingEnabled = true };
        try
        {
            var opened = new TaskCompletionSource<bool>();
            player.MediaOpened += (_, _) => opened.TrySetResult(true);
            player.MediaFailed += (_, e) => opened.TrySetException(e.ErrorException);
            player.Open(new Uri(video));
            if (await Task.WhenAny(opened.Task, Task.Delay(10000)) != opened.Task) throw new InvalidOperationException("The video did not open.");
            await opened.Task;
            int width = Math.Min(1920, player.NaturalVideoWidth);
            if (width <= 0) throw new InvalidOperationException("This file has no picture.");
            int height = Math.Max(1, width * player.NaturalVideoHeight / player.NaturalVideoWidth);

            player.Pause();
            player.Position = player.NaturalDuration.HasTimeSpan && player.NaturalDuration.TimeSpan.TotalSeconds < 2 ? TimeSpan.Zero : TimeSpan.FromSeconds(1);
            await Task.Delay(700); // the frame arrives some time after the seek

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawVideo(player, new Rect(0, 0, width, height));
            var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(visual);
            var jpg = new JpegBitmapEncoder { QualityLevel = 90 };
            jpg.Frames.Add(BitmapFrame.Create(frame));
            using var file = File.Create(PosterFor(video));
            jpg.Save(file);
        }
        finally { player.Close(); }
    }
}
