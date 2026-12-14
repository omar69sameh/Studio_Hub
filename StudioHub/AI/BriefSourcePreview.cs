using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StudioHub;

internal static class BriefSourcePreview
{
    internal static async Task OpenAsync(Window owner, string title, string text, IReadOnlyList<BriefAttachment> attachments,
        BriefSourceLocation location)
    {
        var preview = await Task.Run(() => BriefSourceReader.Preview(text, attachments, location));
        if (!owner.IsVisible)
            return;
        var window = new Window
        {
            Title = title,
            Owner = owner,
            Width = 880,
            Height = 700,
            MaxHeight = SystemParameters.WorkArea.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = preview.Picture is byte[] picture ? new Image { Source = LoadPicture(picture), Stretch = Stretch.None }
                    : new TextBlock { Text = preview.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 810, Margin = new Thickness(20) }
            }
        };
        window.ShowDialog();
    }

    private static BitmapImage LoadPicture(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        return image;
    }
}
