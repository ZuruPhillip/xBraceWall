using System.Globalization;
using System.Windows;
using System.Windows.Data;
namespace WallInspection.Wpf.Views;

    /// <summary>Bool → Visibility</summary>
    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var boolVal = value switch
            {
                bool b => b,
                string s => !string.IsNullOrEmpty(s),
                _ => value != null
            };

            if (parameter is string p && p == "invert")
                boolVal = !boolVal;
            return boolVal ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>Bool 取反（用于 IsEnabled 绑定）</summary>
    public class BoolInvertConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is bool b ? !b : true;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

