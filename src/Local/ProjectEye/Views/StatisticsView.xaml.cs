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

        private void DaySection_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool wide = e.NewSize.Width >= 630;
            CalendarColumn.Width = new GridLength(wide ? 240 : 0);
            Grid.SetColumnSpan(TimelineCard, wide ? 1 : 2);
            Grid.SetRow(DateCard, wide ? 0 : 1);
            Grid.SetColumn(DateCard, wide ? 1 : 0);
            Grid.SetColumnSpan(DateCard, wide ? 1 : 2);
            DateCard.Margin = wide ? new Thickness(8, 0, 0, 0) : new Thickness(0, 8, 0, 0);
        }

        private void Date_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!updatingCalendar && StatisticsCalendar.SelectedDate is DateTime date) ShowDate(date);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => ShowDate(selected);
        private void Current_Click(object sender, RoutedEventArgs e)
        {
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
            var longest = slices.Where(slice => slice.Kind == EyeSegmentKind.Screen)
                .Select(slice => slice.End - slice.Start).DefaultIfEmpty().Max();
            string Format(TimeSpan value) => SettingsWindowSession.FormatStatisticsDuration(value);
            string Text(string key) => SettingsWindowSession.Text(key);
            TimelineSummary.Text = slices.Count == 0 ? Text("StatsTimelineEmpty") :
                Text("StatsLongest") + "  " + (longest == TimeSpan.Zero ? "—" : Format(longest)) +
                "  ·  " + Text("StatsCompletedBreaks") + "  " +
                string.Format(culture, Text("StatsBreakCount"), slices.Count(slice => slice.CompletedHere));
            SegmentList.ItemsSource = slices.Select(slice =>
                slice.Start.ToLocalTime().ToString("T", culture) + " – " + slice.End.ToLocalTime().ToString("T", culture) +
                " · " + Text("StatsSegment" + slice.Kind) + (slice.Active ? " · " + Text("StatsTimelineActive") : "") +
                " · " + Format(slice.End - slice.Start));
            TimelinePlot.Visibility = SegmentDetails.Visibility = slices.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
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
                var bar = new Border { Width = 16, Height = 80.0 * seconds / maximum, VerticalAlignment = VerticalAlignment.Bottom };
                bar.SetResourceReference(BackgroundProperty, seconds == maximum ? "StatsWarning" : "StatsAccent");
                var plot = new Grid { Height = 84 };
                plot.Children.Add(bar);
                var cell = new StackPanel();
                cell.Children.Add(plot);
                cell.Children.Add(new TextBlock { Text = day.ToString("ddd", culture), TextAlignment = TextAlignment.Center });
                var button = new Button
                {
                    Content = cell, Style = (Style)FindResource("StatisticsButton"), IsEnabled = day <= DateTime.Today,
                    ToolTip = day.ToString("D", culture) + " · " + (seconds > 0 ? Format(TimeSpan.FromSeconds(seconds)) : "—"),
                    Padding = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                if (day == selected) button.SetResourceReference(BorderBrushProperty, "StatsAccent");
                button.Click += (sender, args) => ShowDate(day);
                WeekBars.Children.Add(button);
            }
            int selectedSeconds = records[selected].FirstOrDefault()?.LongestSessionSeconds ?? 0;
            LongestWarning.Text = Text("StatsLongest") + "  " +
                (selectedSeconds > 0 ? Format(TimeSpan.FromSeconds(selectedSeconds)) : "—");
        }

        private void TimelinePlot_SizeChanged(object sender, SizeChangedEventArgs e) => DrawTimeline();

        private void DrawTimeline()
        {
            if (TimelinePlot == null) return;
            TimelinePlot.Children.Clear();
            double width = TimelinePlot.ActualWidth;
            if (slices.Count == 0 || width <= 0) return;
            var start = slices[0].Start;
            double duration = Math.Max(1, (slices.Max(slice => slice.End) - start).TotalSeconds);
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
                Canvas.SetLeft(mark, Math.Min(width - mark.Width, width * (slice.Start - start).TotalSeconds / duration));
                Canvas.SetTop(mark, screen ? 2 : 26);
                TimelinePlot.Children.Add(mark);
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
