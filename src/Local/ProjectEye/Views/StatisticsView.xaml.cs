using Project1.UI.Controls.ChartControl.Models;
using Project1.UI.Cores;
using ProjectEye.Core;
using ProjectEye.Core.Service;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ProjectEye.ViewModels;
using System.Windows.Media;

namespace ProjectEye.Views
{
    public partial class StatisticsView : UserControl
    {
        public StatisticsView()
        {
            InitializeComponent();
            ApplyPalette();
            var theme = (ThemeService)WindowManager.serviceCollection.GetInstance(typeof(ThemeService).FullName);
            Loaded += (sender, args) =>
            {
                ApplyPalette();
                var statistics = (StatisticViewModel)WindowManager.GetCreateViewModel("StatisticWindow");
                statistics.RefreshData();
                statistics.LoadImages();
                DataContext = statistics;
                theme.OnChangedTheme += ThemeChanged;
                SystemParameters.StaticPropertyChanged += AccessibilityChanged;
            };
            Unloaded += (sender, args) =>
            {
                theme.OnChangedTheme -= ThemeChanged;
                SystemParameters.StaticPropertyChanged -= AccessibilityChanged;
            };
        }

        private void ThemeChanged(string previous, string current) => ApplyPalette();

        private void AccessibilityChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast)) ApplyPalette();
        }

        private void ApplyPalette()
        {
            bool dark = UIDefaultSetting.DefaultThemeName == "Dark";
            bool contrast = SystemParameters.HighContrast;
            Resources["StatsBackground"] = contrast ? SystemColors.WindowBrush : Brush(dark ? "#262626" : "#F9F9F9");
            Resources["StatsCard"] = contrast ? SystemColors.WindowBrush : Brush(dark ? "#2E2E2E" : "#FFFFFF");
            Resources["StatsBorder"] = contrast ? SystemColors.WindowTextBrush : Brush(dark ? "#3D3D3D" : "#E5E5E5");
            Resources["StatsText"] = contrast ? SystemColors.WindowTextBrush : Brush(dark ? "#F5F5F5" : "#1A1A1A");
            Resources["StatsSecondary"] = contrast ? SystemColors.WindowTextBrush : Brush(dark ? "#C7C7C7" : "#595959");
            Resources["StatsSelection"] = contrast ? SystemColors.ControlBrush : Brush(dark ? "#414141" : "#EBEBEB");
            Resources["StatsTrack"] = contrast ? SystemColors.ControlBrush : Brush(dark ? "#414141" : "#EDEDED");
            Resources["StatsAccent"] = contrast ? SystemColors.WindowTextBrush : Brush(dark ? "#92BAE6" : "#426C9A");
        }

        private static Brush Brush(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }

    public sealed class StatisticsDurationConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double duration ? FormatDuration(duration, (string)parameter) : null;

        internal static string FormatDuration(double value, string unit)
        {
            var duration = TimeSpan.FromSeconds(Math.Round(value * (unit == "hours" ? 3600 : 60)));
            int hours = (int)duration.TotalHours;
            if (hours > 0)
            {
                string wholeHours = WithUnit(hours, "Lang_Hours_n");
                return duration.Minutes == 0 ? wholeHours : wholeHours + " " + WithUnit(duration.Minutes, "Lang_Minutes_n");
            }

            if (duration.Minutes == 0 && duration.Seconds > 0)
                return WithUnit(duration.Seconds, "Lang_Seconds_n");

            string minutes = WithUnit(duration.Minutes, "Lang_Minutes_n");
            return duration.Seconds == 0 ? minutes : minutes + " " + WithUnit(duration.Seconds, "Lang_Seconds_n");
        }

        private static string WithUnit(int value, string resource) => $"{value} {Application.Current.Resources[resource]}";

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public sealed class StatisticsRowsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is IEnumerable<ChartDataModel> points)) return null;
            double maximum = points.Select(point => point.Value).DefaultIfEmpty().Max();
            if (maximum <= 0) return null;

            string unit = parameter as string;
            var todayLabel = Application.Current.Resources["Lang_today"];
            return points.Select(point => new Row
            {
                Label = point.IsSelected ? $"{point.Tag} · {todayLabel}" : point.Tag,
                Value = point.Value,
                Maximum = maximum,
                IsToday = point.IsSelected,
                Amount = unit == null ? $"{point.Value:0} {Application.Current.Resources["Lang_x_n"]}"
                    : StatisticsDurationConverter.FormatDuration(point.Value, unit)
            }).ToArray();
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        public sealed class Row
        {
            public string Label { get; set; }
            public double Value { get; set; }
            public double Maximum { get; set; }
            public bool IsToday { get; set; }
            public string Amount { get; set; }
        }
    }
}
