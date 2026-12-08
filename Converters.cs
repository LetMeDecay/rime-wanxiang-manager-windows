using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using WanxiangManager.Models;

namespace WanxiangManager;

public class IndexToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int index && parameter is string paramStr && int.TryParse(paramStr, out int target))
        {
            return index == target ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class IndexToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is int idx && parameter is string s && int.TryParse(s, out int target) && idx == target;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b && b && parameter is string s && int.TryParse(s, out int target))
        {
            return target;
        }
        return System.Windows.Data.Binding.DoNothing;
    }
}

public class SeverityToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = new(System.Windows.Media.Color.FromRgb(16, 124, 16));
    private static readonly SolidColorBrush WarnBrush = new(System.Windows.Media.Color.FromRgb(198, 105, 0));
    private static readonly SolidColorBrush ErrBrush = new(System.Windows.Media.Color.FromRgb(196, 43, 28));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DiagnosticSeverity sev
            ? sev switch
            {
                DiagnosticSeverity.Ok => OkBrush,
                DiagnosticSeverity.Warning => WarnBrush,
                DiagnosticSeverity.Error => ErrBrush,
                _ => OkBrush
            }
            : OkBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b && b ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
