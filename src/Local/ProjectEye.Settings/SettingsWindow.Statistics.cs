using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.Foundation;
using Windows.Graphics;

namespace ProjectEye.Settings;

public sealed partial class SettingsWindow
{
    private void RenderStatistics(StatisticsSnapshot data)
    {
        var labels = data.Labels;
        var palette = StatisticsPalette.ForTheme(snapshot.Dark);
        statisticsBackdrop.Background = palette.Background;
        var selected = data.Days.Single(day => day.Date == data.SelectedDate);
        var dayCard = new StackPanel { Name = "StatisticsDayCard", Spacing = 10 };

        var header = new Grid { RowSpacing = 6, ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var date = StatisticsText(selected.Detail + (selected.Today ? " · " + labels["today"] : ""),
            18, emphasis: true);
        date.Name = "StatisticsTimelineDate";
        date.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(date);

        var chooseDate = new Button { Name = "StatisticsChooseDate", Content = labels["StatsCalendarDate"] + "  ▾" };
        var dateFlyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var calendar = new StatisticsCalendar(data, palette, chosen =>
        {
            dateFlyout.Hide();
            _ = Request("statisticsSelectDate", StatisticsPage, value: chosen.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        });
        calendar.View.Width = 264;
        calendar.Select(DateTime.ParseExact(selected.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture));
        dateFlyout.Content = calendar.View;
        chooseDate.Flyout = dateFlyout;
        var today = StatisticsPeriodButton(labels["StatsReturnToday"], labels["StatsReturnToday"], "today", enabled: true);
        today.Name = "StatisticsReturnToday";
        var dateActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        dateActions.Children.Add(chooseDate);
        dateActions.Children.Add(today);
        header.Children.Add(dateActions);
        Grid.SetColumn(dateActions, 1);
        header.SizeChanged += (_, args) =>
        {
            bool narrow = args.NewSize.Width < 480;
            Grid.SetRow(dateActions, narrow ? 1 : 0);
            Grid.SetColumn(dateActions, narrow ? 0 : 1);
        };
        dayCard.Children.Add(header);

        var summary = new Grid { ColumnSpacing = 10 };
        AddStatisticsColumns(summary, 2);
        var longest = new StackPanel { Spacing = 2 };
        longest.Children.Add(StatisticsText(labels["StatsLongest"], 13, foreground: palette.Secondary));
        var longestValue = StatisticsText(selected.Longest, 26, emphasis: true, foreground: palette.CautionText);
        longestValue.Name = "StatisticsLongestValue";
        longest.Children.Add(longestValue);
        summary.Children.Add(longest);
        var breaks = new StackPanel { Spacing = 2 };
        breaks.Children.Add(StatisticsText(labels["StatsCompletedBreaks"], 13, foreground: palette.Secondary));
        int count = data.Timeline.Segments.Length == 0 ? selected.CompletedBreaks : data.Timeline.Completed;
        string breakValue = data.Timeline.Segments.Length > 0 || selected.LongestSeconds > 0 || count > 0
            ? string.Format(labels["StatsBreakCount"], count) : "—";
        breaks.Children.Add(StatisticsText(breakValue, 22, emphasis: true, foreground: palette.Positive));
        Grid.SetColumn(breaks, 1);
        summary.Children.Add(breaks);
        dayCard.Children.Add(summary);

        dayCard.Children.Add(BuildTimeline(data.Timeline, labels, palette, selected.Date));
        if (!data.Recording)
            dayCard.Children.Add(StatisticsText(labels["StatsRecordingOff"], 12, foreground: palette.Secondary));
        dayCard.Children.Add(new Border { Height = 1, Background = palette.Frame });
        dayCard.Children.Add(BuildWeek(data, palette, selected, async day =>
            await Request("statisticsSelectDate", StatisticsPage, value: day.Date)));
        pageBody.Children.Add(StatisticsCard(dayCard, 14, palette));
    }

    private StackPanel BuildTimeline(TimelineSnapshot data, Dictionary<string, string> labels,
        StatisticsPalette palette, string selectedDate)
    {
        var body = new StackPanel { Name = "StatisticsTimelinePlot", Spacing = 4 };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var refresh = new HyperlinkButton { Content = labels["StatsTimelineRefresh"], Padding = new Thickness(3) };
        refresh.Click += async (_, _) => await Request("statisticsSelectDate", StatisticsPage, value: selectedDate);
        actions.Children.Add(refresh);
        if (data.Segments.Length == 0)
        {
            body.Children.Add(StatisticsText(labels["StatsTimelineEmpty"], 12, foreground: palette.Secondary));
            body.Children.Add(actions);
            return body;
        }

        var chart = new Canvas { Height = 64 };
        var baseline = new Line { Y1 = 21, Y2 = 21, Stroke = palette.Frame, StrokeThickness = 1 };
        chart.Children.Add(baseline);
        var peak = data.Segments.Where(segment => segment.Kind == "Screen")
            .Select(segment => segment.End - segment.Start).DefaultIfEmpty().Max();

        var segments = new List<(TimelineSegment Segment, Border Mark)>();
        var list = new ListView
        {
            ItemsSource = data.Segments.Select(segment => segment.Label).ToArray(),
            SelectionMode = ListViewSelectionMode.None, MaxHeight = 216, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(list, labels["StatsTimelineDetails"]);
        foreach (var segment in data.Segments)
        {
            bool screen = segment.Kind == "Screen";
            bool longest = screen && segment.End - segment.Start == peak;
            Brush color = screen ? longest ? palette.CautionFill : palette.Bar :
                segment.Kind == "CompletedRest" ? palette.Positive : palette.Secondary;
            var mark = new Border
            {
                Height = screen ? 22 : 8, Background = color, CornerRadius = new CornerRadius(2),
                Opacity = segment.Active ? 0.75 : 1
            };
            Canvas.SetTop(mark, screen ? 10 : 37);
            ToolTipService.SetToolTip(mark, segment.Label);
            AutomationProperties.SetName(mark, segment.Label);
            chart.Children.Add(mark);
            segments.Add((segment, mark));
        }
        var ticks = new List<(TimelineTick Tick, TextBlock Label)>();
        foreach (var tick in data.Ticks)
        {
            var label = StatisticsText(tick.Label, 11, foreground: palette.Secondary);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetTop(label, 47);
            chart.Children.Add(label);
            ticks.Add((tick, label));
        }
        chart.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            double X(int seconds) => width * (seconds - data.From) / Math.Max(1, data.To - data.From);
            baseline.X2 = width;
            foreach (var item in segments)
            {
                double start = X(item.Segment.Start);
                double end = X(item.Segment.End);
                double markWidth = Math.Min(width, Math.Max(end - start, item.Segment.Kind == "Screen" ? 1 : 3));
                item.Mark.Width = markWidth;
                Canvas.SetLeft(item.Mark, Math.Clamp(start, 0, Math.Max(0, width - markWidth)));
            }
            double previousRight = 0;
            double lastWidth = ticks.Count > 0 ? ticks[^1].Label.DesiredSize.Width : 0;
            for (int index = 0; index < ticks.Count; index++)
            {
                var item = ticks[index];
                double labelWidth = item.Label.DesiredSize.Width;
                double x = Math.Clamp(X(item.Tick.At) - labelWidth / 2, 0, Math.Max(0, width - labelWidth));
                bool edge = index == 0 || index == ticks.Count - 1;
                bool visible = edge || (x >= previousRight + 8 && x + labelWidth + 8 <= width - lastWidth);
                item.Label.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                Canvas.SetLeft(item.Label, x);
                if (visible) previousRight = x + labelWidth;
            }
        };
        body.Children.Add(chart);
        var legend = StatisticsText("", 12, foreground: palette.Secondary);
        void LegendItem(string label, Brush color)
        {
            if (legend.Inlines.Count > 0) legend.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "     " });
            legend.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "■ " + label, Foreground = color });
        }
        LegendItem(labels["StatsSegmentScreen"], palette.AccentText);
        LegendItem(labels["StatsTimelinePeak"], palette.CautionText);
        LegendItem(labels["StatsSegmentCompletedRest"], palette.Positive);
        if (data.Segments.Any(segment => segment.Kind is "Rest" or "InterruptedRest"))
            LegendItem(labels["StatsSegmentRest"] + " / " + labels["StatsSegmentInterruptedRest"], palette.Secondary);
        body.Children.Add(legend);
        list.Width = 270;
        var details = new HyperlinkButton { Content = labels["StatsTimelineDetails"], Padding = new Thickness(3) };
        var detailsFlyout = new Flyout { Content = list };
        details.Click += (_, _) => detailsFlyout.ShowAt(details);
        actions.Children.Add(details);
        body.Children.Add(actions);
        return body;
    }

    private StackPanel BuildWeek(StatisticsSnapshot data, StatisticsPalette palette,
        StatisticsDay selected, Func<StatisticsDay, Task> select)
    {
        var labels = data.Labels;
        var body = new StackPanel { Spacing = 6 };
        var header = new Grid { ColumnSpacing = 5 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var previous = StatisticsPeriodButton("\uE76B", labels["StatsPrevious"], "previous", data.CanPrevious);
        var next = StatisticsPeriodButton("\uE76C", labels["StatsNext"], "next", data.CanNext);
        header.Children.Add(previous);
        var range = StatisticsText(data.Title, 14, emphasis: true, foreground: palette.Secondary);
        range.Name = "StatisticsWeekRange";
        range.TextAlignment = TextAlignment.Center;
        range.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(range, labels["StatsWeek"] + " · " + data.Title);
        Grid.SetColumn(range, 1);
        header.Children.Add(range);
        Grid.SetColumn(next, 2);
        header.Children.Add(next);
        body.Children.Add(header);

        var days = new Grid { Name = "StatisticsWeekBars", ColumnSpacing = 4 };
        AutomationProperties.SetName(days, labels["StatsDailyLongest"]);
        AddStatisticsColumns(days, 7);
        body.Children.Add(days);
        int peak = data.Days.Max(day => day.LongestSeconds);
        for (int index = 0; index < data.Days.Length; index++)
        {
            var day = data.Days[index];
            bool active = day.Date == selected.Date;
            bool isPeak = peak > 0 && day.LongestSeconds == peak;
            var content = new StackPanel { Spacing = 5, Margin = new Thickness(0, 3, 0, 3) };
            var dayName = StatisticsText(day.Label, 12, emphasis: active, foreground: active ? palette.AccentText : palette.Primary);
            dayName.TextAlignment = TextAlignment.Center;
            content.Children.Add(dayName);

            var track = new Grid { Background = palette.Frame, Height = 5, Margin = new Thickness(2, 0, 2, 0) };
            var fill = new Border { Background = isPeak ? palette.CautionFill : palette.Bar,
                HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(2) };
            track.Children.Add(fill);
            track.SizeChanged += (_, args) =>
                fill.Width = peak > 0 ? args.NewSize.Width * day.LongestSeconds / peak : 0;
            content.Children.Add(track);

            string duration = day.LongestSeconds >= 60
                ? Math.Round(day.LongestSeconds / 60.0, MidpointRounding.AwayFromZero) + " " + labels["SettingsMinuteUnit"]
                : day.LongestSeconds > 0 ? day.LongestSeconds + " " + labels["Seconds_n"] : "—";
            var amount = StatisticsText(duration, 11, foreground: isPeak ? palette.CautionText : palette.Secondary);
            amount.TextAlignment = TextAlignment.Center;
            content.Children.Add(amount);
            var button = new RadioButton
            {
                Style = (Style)Application.Current.Resources["StatisticsDayStyle"],
                Content = content, CommandParameter = day, GroupName = "StatisticsDates",
                IsEnabled = !day.Future, IsChecked = active,
                BorderThickness = new Thickness(1),
                BorderBrush = active ? palette.Bar : palette.HighContrast ? palette.Frame : palette.Transparent,
                Background = active ? palette.Background : palette.Transparent
            };
            string description = day.Detail + " · " + labels["StatsLongest"] + " " + day.Longest;
            AutomationProperties.SetName(button, description);
            ToolTipService.SetToolTip(button, description);
            button.Checked += async (_, _) => await select(day);
            Grid.SetColumn(button, index);
            days.Children.Add(button);
        }
        return body;
    }

    private Button StatisticsPeriodButton(string content, string label, string command, bool enabled)
    {
        var button = new Button { Content = content, IsEnabled = enabled, MinWidth = 42, MinHeight = 36 };
        if (command != "today") button.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets");
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += async (_, _) => await Request("statisticsPeriod", StatisticsPage, value: command);
        return button;
    }

    private static void AddStatisticsColumns(Grid grid, int count)
    {
        for (int index = 0; index < count; index++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private static TextBlock StatisticsText(string content, int size = 14, bool emphasis = false, Brush? foreground = null)
    {
        var text = new TextBlock
        {
            Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap,
            FontWeight = emphasis ? FontWeights.SemiBold : FontWeights.Normal
        };
        if (foreground != null) text.Foreground = foreground;
        return text;
    }

    private static Border StatisticsCard(UIElement content, int padding, StatisticsPalette palette) => new()
    {
        Background = palette.Surface, BorderBrush = palette.Frame, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(padding), Child = content
    };

    private sealed record StatisticsPalette(Brush Background, Brush Surface, Brush Primary, Brush Secondary,
        Brush Frame, Brush Bar, Brush AccentText, Brush CautionFill, Brush CautionText, Brush Positive,
        bool HighContrast = false)
    {
        public Brush Transparent { get; } = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));

        public static StatisticsPalette ForTheme(bool dark)
        {
            static Brush Solid(uint rgb) => new SolidColorBrush(Color.FromArgb(255,
                (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            if (new AccessibilitySettings().HighContrast)
            {
                var settings = new UISettings();
                Brush SystemTone(UIElementType type) => new SolidColorBrush(settings.UIElementColor(type));
                var window = SystemTone(UIElementType.Window);
                var text = SystemTone(UIElementType.WindowText);
                return new(window, window, text, text, text, text, text, text, text, text, HighContrast: true);
            }
            if (dark)
            {
                var primary = Solid(0xF0F4F7);
                var blue = Solid(0x83CAF0);
                var amber = Solid(0xF2B982);
                return new(Solid(0x14181D), Solid(0x202930), primary, Solid(0xACBBC9), Solid(0x354451),
                    blue, blue, amber, Solid(0xFFAC7D), Solid(0x85D6BC));
            }
            var ink = Solid(0x18242D);
            return new(Solid(0xF9F9F9), Solid(0xFFFFFF), ink, Solid(0x485A67), Solid(0xD5DFE6),
                Solid(0x397FA4), Solid(0x1E6085), Solid(0xAC6327), Solid(0xA13C24), Solid(0x236F57));
        }
    }

    private async Task VerifyStatisticsPage()
    {
        shellRoot.UpdateLayout();
        if (snapshot.Statistics is not { Days.Length: 7 } week ||
            FindVisual(pageBody, "StatisticsDayCard") is not StackPanel dayCard ||
            pageBody.Children[1] is not Border frame || frame.Child != dayCard || pageBody.Children.Count != 2 ||
            FindVisual(dayCard, "StatisticsTimelinePlot") is not StackPanel ||
            FindVisual(dayCard, "StatisticsWeekBars") is not Grid { Children.Count: 7 } ||
            FindVisual(dayCard, "StatisticsDatePicker") != null ||
            snapshot.Fields.Length != 0)
            throw new InvalidOperationException("The statistics page must use one card with a compact week strip and a hidden calendar.");

        Button DateButton() => (Button)FindVisual(pageBody, "StatisticsChooseDate")!;
        StackPanel Calendar() => (StackPanel)((Flyout)DateButton().Flyout).Content;
        Grid CalendarDays() => (Grid)FindVisual(Calendar(), "StatisticsCalendarDays")!;
        void VerifyMonth(DateTime date)
        {
            var culture = CultureInfo.GetCultureInfo(week.Culture);
            var heading = (TextBlock)FindVisual(Calendar(), "StatisticsCalendarMonth")!;
            if (heading.Text != date.ToString("Y", culture) ||
                CalendarDays().Children.OfType<RadioButton>().Count() != DateTime.DaysInMonth(date.Year, date.Month))
                throw new InvalidOperationException("The displayed month or its day cells are out of sync.");
        }

        async Task WaitForDate(string expected)
        {
            for (int attempt = 0; attempt < 40 && snapshot.Statistics?.SelectedDate != expected; attempt++)
                await Task.Delay(50);
            shellRoot.UpdateLayout();
            if (snapshot.Statistics?.SelectedDate != expected)
                throw new InvalidOperationException("Selecting a date did not update the timeline and week.");
            var selected = snapshot.Statistics.Days.Single(day => day.Date == expected);
            if (FindVisual(pageBody, "StatisticsTimelineDate") is not TextBlock selectedDate ||
                !selectedDate.Text.StartsWith(selected.Detail, StringComparison.Ordinal) ||
                FindVisual(pageBody, "StatisticsLongestValue") is not TextBlock { Foreground: SolidColorBrush warning } longest ||
                longest.Text != selected.Longest ||
                (!new AccessibilitySettings().HighContrast && warning.Color.R <= warning.Color.B) ||
                FindVisual(pageBody, "StatisticsWeekBars") is not Grid bars ||
                !Equals(bars.Children.OfType<RadioButton>().SingleOrDefault(button => button.IsChecked == true)?.CommandParameter, selected))
                throw new InvalidOperationException("The timeline, orange longest value and selected week cell do not agree.");
        }

        void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();

        DateTime today = DateTime.ParseExact(week.SelectedDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        await WaitForDate(week.SelectedDate);
        VerifyMonth(today);
        var past = await Request("statisticsPeriod", StatisticsPage, value: "previous");
        if (past?.Statistics is not { CanNext: true } previous || previous.Days[^1].Date.CompareTo(week.Days[0].Date) >= 0)
            throw new InvalidOperationException("The previous week did not load.");
        Invoke((Button)FindVisual(pageBody, "StatisticsReturnToday")!);
        await WaitForDate(week.SelectedDate);
        VerifyMonth(today);

        ((Flyout)DateButton().Flyout).ShowAt(DateButton());
        await Task.Delay(100);
        shellRoot.UpdateLayout();
        if (Calendar().ActualWidth <= 0)
            throw new InvalidOperationException("The on-demand calendar did not open.");
        Invoke((Button)FindVisual(Calendar(), "StatisticsPreviousMonth")!);
        await Task.Delay(100);
        shellRoot.UpdateLayout();
        VerifyMonth(today.AddMonths(-1));
        var earlierDay = CalendarDays().Children.OfType<RadioButton>().First();
        earlierDay.IsChecked = true;
        await WaitForDate(((DateTime)earlierDay.Tag).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var weekStrip = (Grid)FindVisual(pageBody, "StatisticsWeekBars")!;
        var neighbor = weekStrip.Children.OfType<RadioButton>().First(button => button.IsEnabled && button.IsChecked != true);
        neighbor.IsChecked = true;
        await WaitForDate(((StatisticsDay)neighbor.CommandParameter).Date);

        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        var previousSize = AppWindow.Size;
        try
        {
            foreach (bool maximized in new[] { false, true })
            {
                if (maximized) presenter.Maximize();
                else AppWindow.Resize(new SizeInt32(720, 580));
                await Task.Delay(120);
                shellRoot.UpdateLayout();
                var bars = (Grid)FindVisual(pageBody, "StatisticsWeekBars")!;
                foreach (var cell in bars.Children.OfType<RadioButton>())
                {
                    var position = cell.TransformToVisual(scroll).TransformPoint(new Point());
                    if (cell.ActualWidth < 20 || position.X < -1 || position.X + cell.ActualWidth > scroll.ActualWidth + 1)
                        throw new InvalidOperationException("A day in the compact week strip is clipped.");
                }
            }
        }
        finally
        {
            presenter.Restore();
            AppWindow.Resize(previousSize);
        }
    }
}
