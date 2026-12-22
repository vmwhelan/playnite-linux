using Avalonia.Data.Converters;
using Avalonia.Media;
using Playnite.SDK;

namespace Playnite.UI.Views
{
    /// <summary>A notification's icon and colour by type (upstream's NotificationIconConverter).</summary>
    public static class NotificationIcon
    {
        public static readonly IValueConverter Glyph = new FuncValueConverter<NotificationType, string>(type =>
            type == NotificationType.Error ? "\uf026" : "\uef4e");

        public static readonly IValueConverter Brush = new FuncValueConverter<NotificationType, IBrush>(type =>
            type == NotificationType.Error ? new SolidColorBrush(Color.FromRgb(0xE0, 0x6C, 0x6C)) : new SolidColorBrush(Color.FromRgb(0x6C, 0xA8, 0xE0)));
    }
}
