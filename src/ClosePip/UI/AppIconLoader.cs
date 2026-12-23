using System.Drawing;
using System.Reflection;

namespace ClosePip.UI;

internal static class AppIconLoader
{
    private const string ResourceName = "ClosePip.Resources.AppIcon.ico";

    internal static Icon LoadIcon(Size? size = null)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream is null) return (Icon)SystemIcons.Application.Clone();
        return size is { } requested ? new Icon(stream, requested) : new Icon(stream);
    }

    internal static Bitmap LoadBitmap(int size)
    {
        using var icon = LoadIcon(new Size(size, size));
        return icon.ToBitmap();
    }
}
