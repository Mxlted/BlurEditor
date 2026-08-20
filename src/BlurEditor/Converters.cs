using System.Globalization;
using System.Windows.Data;

namespace BlurEditor;

/// <summary>True → fully opaque, false → dimmed. Used by the mask list to fade disabled masks.</summary>
public sealed class BooleanToOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? 1.0 : 0.4;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}
