using Project1.UI.Cores;
using ProjectEye.Core;
using ProjectEye.Core.Models.Statistic;
using ProjectEye.Core.Service;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProjectEye.Views
{
    public partial class StatisticsView : UserControl
    {
        private DateTime selected = DateTime.Today;
        private bool updatingCalendar;
        private List<StatisticService.TimelineSlice> slices = new List<StatisticService.TimelineSlice>();

        private static StatisticService Records =>
            (StatisticService)WindowManager.serviceCollection.GetInstance(typeof(StatisticService).FullName);

        private static CultureInfo StatisticsCulture => CultureInfo.GetCultureInfo(
            Application.Current.Resources[UIDefaultSetting.LanguageResourceKey] is System.Windows.Markup.XmlLanguage language
                ? language.IetfLanguageTag : "en-US");

        public StatisticsView()
        {
            InitializeComponent();
            var theme = (ThemeService)WindowManager.serviceCollection.GetInstance(typeof(ThemeService).FullName);
            Loaded += (sender, args) =>
            {
                theme.OnChangedTheme += ThemeChanged;
                SystemParameters.StaticPropertyChanged += AccessibilityChanged;
                ApplyPalette();
                StatisticsCalendar.DisplayDateStart = SettingsWindowSession.FirstStatisticsDate;
                StatisticsCalendar.DisplayDateEnd = DateTime.Today;
                ShowDate(selected);
            };
            Unloaded += (sender, args) =>
            {
                theme.OnChangedTheme -= ThemeChanged;
                SystemParameters.StaticPropertyChanged -= AccessibilityChanged;
            };
        }

        private void ChooseDate_Click(object sender, RoutedEventArgs e)
        {
            StatisticsCalendar.DisplayMode = CalendarMode.Month;
            StatisticsCalendar.DisplayDate = selected;
            DatePopup.IsOpen = true;
        }

        private void SegmentDetails_Click(object sender, RoutedEventArgs e) => DetailPopup.IsOpen = true;

        private void Date_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (updatingCalendar || !(StatisticsCalendar.SelectedDate is DateTime date)) return;
            DatePopup.IsOpen = false;
            ShowDate(date);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => ShowDate(selected);
        private void Current_Click(object sender, RoutedEventArgs e)
        {
            DatePopup.IsOpen = false;
            StatisticsCalendar.DisplayMode = CalendarMode.Month;
            ShowDate(DateTime.Today);
        }
        private void Previous_Click(object sender, RoutedEventArgs e) => ShowDate(selected.AddDays(-7));
        private void Next_Click(object sender, RoutedEventArgs e) => ShowDate(selected.AddDays(7));

        private void ShowDate(DateTime date)
        {
            if (date < SettingsWindowSession.FirstStatisticsDate) return;
            selected = date > DateTime.Today ? DateTime.Today : date;
            updatingCalendar = true;
            StatisticsCalendar.SelectedDate = selected;
            StatisticsCalendar.DisplayDate = selected;
            updatingCalendar = false;

            var culture = StatisticsCulture;
            TimelineDate.Text = selected.ToString("D", culture);
            slices = Records.ReadTimeline(selected);
            string Format(TimeSpan value) => SettingsWindowSession.FormatStatisticsDuration(value);
            string Text(string key) => SettingsWindowSession.Text(key);
            SegmentList.ItemsSource = slices.Select(slice =>
                slice.Start.ToLocalTime().ToString("T", culture) + " – " + slice.End.ToLocalTime().ToString("T", culture) +
                " · " + Text("StatsSegment" + slice.Kind) + (slice.Active ? " · " + Text("StatsTimelineActive") : "") +
                " · " + Format(slice.End - slice.Start));
            TimelineEmpty.Visibility = slices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TimelinePlot.Visibility = TimelineLegend.Visibility = SegmentDetails.Visibility =
                slices.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            DrawTimeline();

            var start = SettingsWindowSession.StartOfStatisticsWeek(selected);
            WeekRange.Text = start.ToString("d", culture) + " – " + start.AddDays(6).ToString("d", culture);
            Previous.IsEnabled = start > SettingsWindowSession.FirstStatisticsDate;
            Next.IsEnabled = start < SettingsWindowSession.StartOfStatisticsWeek(DateTime.Today);
            var records = Records.ReadDashboard(start, start.AddDays(7)).ToLookup(row => row.Date);
            int maximum = Math.Max(1, records.SelectMany(group => group).Select(row => row.LongestSessionSeconds).DefaultIfEmpty().Max());
            WeekBars.Children.Clear();
            for (int index = 0; index < 7; index++)
            {
                var day = start.AddDays(index);
                int seconds = records[day].FirstOrDefault()?.LongestSessionSeconds ?? 0;
                var bar = new Border { Height = 5, Width = 0, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
                bar.SetResourceReference(BackgroundProperty, seconds == maximum ? "StatsWarning" : "StatsAccent");
                var track = new Grid { Height = 5, Margin = new Thickness(1, 5, 1, 4) };
                track.SetResourceReference(BackgroundProperty, "StatsBorder");
                track.Children.Add(bar);
                track.SizeChanged += (sender, args) => bar.Width = args.NewSize.Width * seconds / maximum;
                var cell = new StackPanel();
                cell.Children.Add(new TextBlock { Text = day.ToString("ddd", culture), TextAlignment = TextAlignment.Center });
                cell.Children.Add(track);
                string amount = seconds >= 60 ? Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero) + " " + Text("SettingsMinuteUnit")
                    : seconds > 0 ? seconds + " " + Text("Seconds_n") : "—";
                cell.Children.Add(new TextBlock { Text = amount, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
                var button = new Button
                {
                    Content = cell, Style = (Style)FindResource("StatisticsButton"), IsEnabled = day <= DateTime.Today,
                    Margin = new Thickness(1, 0, 1, 0),
                    ToolTip = day.ToString("D", culture) + " · " + (seconds > 0 ? Format(TimeSpan.FromSeconds(seconds)) : "—"),
                    Padding = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                if (day == selected) button.SetResourceReference(BorderBrushProperty, "StatsAccent");
                button.Click += (sender, args) => ShowDate(day);
                WeekBars.Children.Add(button);
            }
            var daily = records[selected].FirstOrDefault();
            int selectedSeconds = daily?.LongestSessionSeconds ?? 0;
            LongestValue.Text = selectedSeconds > 0 ? Format(TimeSpan.FromSeconds(selectedSeconds)) : "—";
            int count = slices.Count == 0 ? daily?.CompletedIntervals ?? 0 : slices.Count(slice => slice.CompletedHere);
            BreakValue.Text = slices.Count > 0 || selectedSeconds > 0 || count > 0
                ? string.Format(culture, Text("StatsBreakCount"), count) : "—";
        }

        private void TimelinePlot_SizeChanged(object sender, SizeChangedEventArgs e) => DrawTimeline();

        private void DrawTimeline()
        {
            if (TimelinePlot == null) return;
            TimelinePlot.Children.Clear();
            double width = TimelinePlot.ActualWidth;
            if (slices.Count == 0 || width <= 0) return;
            var start = slices[0].Start;
            var end = slices.Max(slice => slice.End);
            double duration = Math.Max(1, (end - start).TotalSeconds);
            string Clock(DateTimeOffset value) => value.ToLocalTime().ToString("t", StatisticsCulture);
            var longest = slices.Where(slice => slice.Kind == EyeSegmentKind.Screen)
                .Select(slice => slice.End - slice.Start).DefaultIfEmpty().Max();
            foreach (var slice in slices)
            {
                bool screen = slice.Kind == EyeSegmentKind.Screen;
                var length = slice.End - slice.Start;
                var fill = screen ? (length == longest ? "StatsWarning" : "StatsAccent") :
                    slice.Kind == EyeSegmentKind.CompletedRest ? "StatsPositive" : "StatsSecondary";
                var mark = new Border { Height = screen ? 20 : 7, Width = Math.Max(2, width * length.TotalSeconds / duration) };
                mark.SetResourceReference(BackgroundProperty, fill);
                mark.ToolTip = Clock(slice.Start) + " – " + Clock(slice.End) + " · " +
                    SettingsWindowSession.Text("StatsSegment" + slice.Kind);
                Canvas.SetLeft(mark, Math.Min(width - mark.Width, width * (slice.Start - start).TotalSeconds / duration));
                Canvas.SetTop(mark, screen ? 2 : 26);
                TimelinePlot.Children.Add(mark);
            }
            var left = new TextBlock { Text = Clock(start), FontSize = 11 };
            var right = new TextBlock { Text = Clock(end), FontSize = 11 };
            foreach (var label in new[] { left, right })
            {
                label.SetResourceReference(ForegroundProperty, "StatsSecondary");
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetTop(label, 37);
            }
            TimelinePlot.Children.Add(left);
            if (left.Text != right.Text && left.DesiredSize.Width + right.DesiredSize.Width + 8 < width)
            {
                Canvas.SetLeft(right, width - right.DesiredSize.Width);
                TimelinePlot.Children.Add(right);
            }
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
            Brush Color(string hex) => (Brush)new BrushConverter().ConvertFromInvariantString(hex);
            Resources["StatsBackground"] = contrast ? SystemColors.WindowBrush : Color(dark ? "#14181D" : "#F9F9F9");
            Resources["StatsSurface"] = contrast ? SystemColors.WindowBrush : Color(dark ? "#202930" : "#FFFFFF");
            Resources["StatsHover"] = contrast ? SystemColors.WindowBrush : Color(dark ? "#293640" : "#EDF1F4");
            Resources["StatsBorder"] = contrast ? SystemColors.WindowTextBrush : Color(dark ? "#354451" : "#D5DFE6");
            Resources["StatsText"] = contrast ? SystemColors.WindowTextBrush : Color(dark ? "#F0F4F7" : "#18242D");
            Resources["StatsSecondary"] = contrast ? SystemColors.WindowTextBrush : Color(dark ? "#ACBBC9" : "#485A67");
            Resources["StatsAccent"] = contrast ? SystemColors.WindowTextBrush : Color(dark ? "#83CAF0" : "#397FA4");
            Resources["StatsWarning"] = contrast ? SystemColors.WindowTextBrush : Color(dark ? "#FFAC7D" : "#A13C24");
            Resources["StatsPositive"] = contrast ? SystemColors.WindowTextBrush : Color(dark ? "#85D6BC" : "#236F57");
        }
    }
}
