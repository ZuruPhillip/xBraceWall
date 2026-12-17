using Station.Localization;
using CncStation.Models.Enums;
using CncStation.Services.DataCheck;
using WallInspection.Wpf.ViewModels;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace WallInspection.Wpf.Views
{
    public partial class DataCheckPage : System.Windows.Controls.Page, IDisposable
    {
        private readonly DataCheckViewModel _viewModel;

        public void Dispose() => _viewModel.Dispose();

        public DataCheckPage(DataCheckViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = _viewModel;
        }
    }

    // ==================== 转换器 ====================

    /// <summary>严重等级 → 颜色 Brushes</summary>
    public class SeverityToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ErrorSeverity severity)
            {
                return severity switch
                {
                    ErrorSeverity.Critical => new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4F)),
                    ErrorSeverity.Error => new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x45)),
                    ErrorSeverity.Warning => new SolidColorBrush(Color.FromRgb(0xFA, 0xAD, 0x14)),
                    ErrorSeverity.Info => new SolidColorBrush(Color.FromRgb(0x16, 0x77, 0xFF)),
                    _ => new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99))
                };
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>严重等级 → 中/英文图标文本</summary>
    public class SeverityToIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ErrorSeverity severity)
            {
                bool isEn = LocalizationService.Instance.CurrentLanguage.StartsWith("en");
                return isEn ? severity.ToDisplayTextEn() : severity.ToDisplayText();
            }
            return "?";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>得分 → 颜色</summary>
    public class ScoreToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double score)
            {
                return score >= 80
                    ? new SolidColorBrush(Color.FromRgb(0x52, 0xC4, 0x1A))
                    : score >= 60
                        ? new SolidColorBrush(Color.FromRgb(0xFA, 0xAD, 0x14))
                        : new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4F));
            }
            return new SolidColorBrush(Colors.Black);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>IsPassed → 状态文本</summary>
    public class IsPassedToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool passed)
            {
                return passed
                    ? LocalizationService.Instance["CheckResult_Pass"]
                    : LocalizationService.Instance["CheckResult_Fail"];
            }
            return "-";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>特征类别结果 → 当前语言对应的类别名称（中文/英文）</summary>
    public class FeatureCategoryNameConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is CncStation.Models.Dtos.FeatureCategoryResult result)
            {
                bool isEn = LocalizationService.Instance.CurrentLanguage.StartsWith("en");
                return isEn ? result.CategoryNameEn : result.CategoryNameCn;
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>不通过特征来源（BIM/MOM）→ 徽标底色</summary>
    public class FailedFeatureSourceBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is string source && string.Equals(source, "MOM", StringComparison.OrdinalIgnoreCase)
                ? new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x45))
                : new SolidColorBrush(Color.FromRgb(0x16, 0x77, 0xFF));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>不通过特征来源（BIM/MOM）→ 当前语言显示文本</summary>
    public class FailedFeatureSourceTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isMom = value is string source
                         && string.Equals(source, "MOM", StringComparison.OrdinalIgnoreCase);
            return LocalizationService.Instance[isMom ? "Label_MomSource" : "Label_BimSource"];
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>特征类别标识字符串 → 当前语言名称（用于异常清单分组头）</summary>
    public class FeatureCategoryKeyNameConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isEn = LocalizationService.Instance.CurrentLanguage.StartsWith("en");
            return DataCheckValidatorBase.GetCategoryDisplayName(value as string, isEn);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

}
