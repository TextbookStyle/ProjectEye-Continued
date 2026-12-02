using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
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
    private int statisticsMetric;

    private void RenderStatistics(StatisticsSnapshot data)
    {
        var labels = data.Labels;
        var palette = StatisticsPalette.ForTheme(snapshot.Dark);
        statisticsBackdrop.Background = palette.Background;
        var timeline = new StackPanel { Name = "StatisticsTimeline", Spacing = 8 };
        var timelineTitle = StatisticsText(labels["StatsTimelineTitle"], 20, emphasis: true);
        var timelineDate = StatisticsText("", foreground: palette.Secondary);
        timelineDate.Name = "StatisticsTimelineDate";
        var timelineContent = new ContentControl
        {
            Name = "StatisticsTimelineContent", HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var refreshTimeline = new Button { Content = labels["StatsTimelineRefresh"] };
        timeline.Children.Add(timelineTitle);
        timeline.Children.Add(timelineDate);
        timeline.Children.Add(timelineContent);
        timeline.Children.Add(refreshTimeline);
        var timelineCard = StatisticsCard(timeline, 14, palette);
        pageBody.Children.Add(timelineCard);

        var periods = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (bool month in new[] { false, true })
        {
            var tab = new ToggleButton
            {
                Content = labels[month ? "StatsMonth" : "StatsWeek"], IsChecked = data.Month == month
            };
            tab.Click += async (_, _) =>
            {
                if (data.Month == month) tab.IsChecked = true;
                else await Request("statisticsPeriod", StatisticsPage, value: month ? "month" : "week");
            };
            periods.Children.Add(tab);
        }
        pageBody.Children.Add(periods);
        pageBody.Children.Add(StatisticsText(data.Title, 20, emphasis: true));
        var dateNavigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        dateNavigation.Children.Add(StatisticsPeriodButton("\uE76B", labels["StatsPrevious"], "previous", data.CanPrevious));
        dateNavigation.Children.Add(StatisticsPeriodButton("\uE76C", labels["StatsNext"], "next", data.CanNext));
        dateNavigation.Children.Add(StatisticsPeriodButton(labels["StatsCurrent"], labels["StatsCurrent"], "today", true));
        pageBody.Children.Add(dateNavigation);

        if (!data.Recording)
            pageBody.Children.Add(StatisticsText(labels["StatsRecordingOff"], foreground: palette.Secondary));

        var selectedDay = data.Days.FirstOrDefault(day => day.Today) ?? data.Days.Last(day => !day.Future);
        var details = new StackPanel { Name = "StatisticsDayDetails", Spacing = 5 };
        var detailDate = StatisticsText("", 16, emphasis: true);
        detailDate.Name = "StatisticsDayDetail";
        var detailDuration = StatisticsText("", 26, emphasis: true, foreground: palette.AccentText);
        var detailAverage = StatisticsText("", foreground: palette.Secondary);
        var detailBreaks = StatisticsText("", foreground: palette.Positive);
        var detailTotals = StatisticsText("", 12, foreground: palette.Secondary);
        foreach (var item in new[] { detailDate, detailDuration, detailAverage, detailBreaks, detailTotals })
            details.Children.Add(item);
        AutomationProperties.SetLiveSetting(detailTotals, AutomationLiveSetting.Polite);
        int timelineRequest = 0;
        async Task ShowTimeline(StatisticsDay day)
        {
            int request = ++timelineRequest;
            timelineDate.Text = day.Detail;
            timelineContent.Content = StatisticsText(labels["StatsTimelineLoading"], foreground: palette.Secondary);
            refreshTimeline.IsEnabled = false;
            var response = await Request("statisticsTimeline", StatisticsPage, value: day.Date);
            if (request != timelineRequest || !pageBody.Children.Contains(timelineCard)) return;
            refreshTimeline.IsEnabled = true;
            timelineContent.Content = response?.Timeline is { } view && view.Date == day.Date
                ? BuildTimeline(view, labels, palette)
                : StatisticsText(labels["StatsTimelineUnavailable"], foreground: palette.Secondary);
        }
        refreshTimeline.Click += async (_, _) => await ShowTimeline(selectedDay);
        void SelectDay(StatisticsDay day)
        {
            selectedDay = day;
            detailDate.Text = day.Detail + (day.Today ? " · " + labels["today"] : "");
            detailDuration.Text = labels["StatsLongest"] + "  " + day.Longest;
            detailAverage.Text = labels["StatsAverage"] + "  " + day.Average;
            detailBreaks.Text = labels["StatsCompletedBreaks"] + "  " + BreakCount(labels, day);
            detailTotals.Text = string.Join("  ·  ", data.Metrics.Zip(day.Amounts, (label, value) => label + " " + value));
            FrameworkElementAutomationPeer.FromElement(detailTotals)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            _ = ShowTimeline(day);
        }
        SelectDay(selectedDay);

        if (data.Month)
        {
            var calendar = StatisticsCard(BuildCalendar(data, palette, selectedDay, SelectDay), 14, palette);
            var detailCard = StatisticsCard(details, 14, palette);
            var columns = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            columns.Children.Add(calendar);
            columns.Children.Add(detailCard);
            Grid.SetColumnSpan(calendar, 2);
            Grid.SetRow(detailCard, 1);
            columns.SizeChanged += (_, args) =>
            {
                bool wide = args.NewSize.Width >= 700;
                columns.ColumnDefinitions[1].Width = new GridLength(wide ? 235 : 0);
                Grid.SetColumnSpan(calendar, wide ? 1 : 2);
                Grid.SetColumn(detailCard, wide ? 1 : 0);
                Grid.SetRow(detailCard, wide ? 0 : 1);
                Grid.SetColumnSpan(detailCard, wide ? 1 : 2);
            };
            pageBody.Children.Add(columns);
        }
        else
        {
            pageBody.Children.Add(StatisticsCard(BuildWeek(data, palette, selectedDay, SelectDay), 14, palette));
            pageBody.Children.Add(StatisticsCard(details, 14, palette));
        }

        var interpretation = new StackPanel { Spacing = 5 };
        interpretation.Children.Add(StatisticsText(data.Insight, emphasis: true, foreground: palette.Positive));
        interpretation.Children.Add(StatisticsText(labels["StatsTimingHint"], 12, foreground: palette.Secondary));
        pageBody.Children.Add(StatisticsCard(interpretation, 12, palette));

        var totals = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        AddStatisticsColumns(totals, 2);
        string[] titles = [.. data.Metrics, labels["StatsLongest"], labels["StatsAverage"]];
        string[] values = [.. data.Totals, data.Longest, data.Average];
        for (int index = 0; index < values.Length; index++)
        {
            if (index % 2 == 0) totals.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cell = new StackPanel { Spacing = 3 };
            cell.Children.Add(StatisticsText(titles[index], foreground: palette.Secondary));
            cell.Children.Add(StatisticsText(values[index], 22, emphasis: true));
            var card = StatisticsCard(cell, 12, palette);
            Grid.SetRow(card, index / 2);
            Grid.SetColumn(card, index % 2);
            totals.Children.Add(card);
        }
        pageBody.Children.Add(StatisticsText(labels["StatsSummary"], 17, emphasis: true));
        pageBody.Children.Add(totals);

        var otherTrends = new StackPanel { Spacing = 10 };
        var metric = new ComboBox { Name = "StatisticsMetric", ItemsSource = data.Metrics, SelectedIndex = statisticsMetric };
        AutomationProperties.SetName(metric, labels["StatsMetric"]);
        otherTrends.Children.Add(metric);
        var plot = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        otherTrends.Children.Add(plot);
        var expander = new Expander { Header = labels["StatsOtherTrends"], Content = otherTrends,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        void SelectMetricDay(StatisticsDay day)
        {
            var dates = FindVisual(pageBody, data.Month ? "StatisticsCalendar" : "StatisticsWeekBars") as Grid;
            var date = dates?.Children.OfType<RadioButton>().FirstOrDefault(button => Equals(button.CommandParameter, day));
            if (date != null) date.IsChecked = true;
        }
        void ShowMetric() => plot.Content = BuildMetricChart(data, statisticsMetric, selectedDay, SelectMetricDay);
        expander.Expanding += (_, _) => ShowMetric();
        metric.SelectionChanged += (_, _) =>
        {
            if (metric.SelectedIndex < 0) return;
            statisticsMetric = metric.SelectedIndex;
            ShowMetric();
        };
        pageBody.Children.Add(expander);
    }

    private static StackPanel BuildTimeline(TimelineSnapshot data, Dictionary<string, string> labels, StatisticsPalette palette)
    {
        var body = new StackPanel { Name = "StatisticsTimelinePlot", Spacing = 8 };
        if (data.Segments.Length == 0)
        {
            body.Children.Add(StatisticsText(labels["StatsTimelineEmpty"], foreground: palette.Secondary));
            return body;
        }

        body.Children.Add(StatisticsText(labels["StatsLongest"] + "  " + data.Longest, 22, emphasis: true));
        body.Children.Add(StatisticsText(labels["StatsCompletedBreaks"] + "  " +
            string.Format(labels["StatsBreakCount"], data.Completed), foreground: palette.Positive));
        var chart = new Canvas { Height = 78 };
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
            Canvas.SetTop(label, 57);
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
        var legends = new StackPanel { Spacing = 3 };
        legends.Children.Add(StatisticsText("■  " + labels["StatsSegmentScreen"], 12, foreground: palette.AccentText));
        legends.Children.Add(StatisticsText("■  " + labels["StatsLongest"], 12, foreground: palette.CautionText));
        legends.Children.Add(StatisticsText("■  " + labels["StatsSegmentCompletedRest"], 12, foreground: palette.Positive));
        if (data.Segments.Any(segment => segment.Kind is "Rest" or "InterruptedRest"))
            legends.Children.Add(StatisticsText("■  " + labels["StatsSegmentRest"] + " / " + labels["StatsSegmentInterruptedRest"],
                12, foreground: palette.Secondary));
        body.Children.Add(legends);
        body.Children.Add(new Expander
        {
            Header = labels["StatsTimelineDetails"], Content = list,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        });
        return body;
    }

    private static string BreakCount(Dictionary<string, string> labels, StatisticsDay day) =>
        day.LongestSeconds > 0 || day.CompletedBreaks > 0 ? string.Format(labels["StatsBreakCount"], day.CompletedBreaks) : "—";

    private static StackPanel BuildWeek(StatisticsSnapshot data, StatisticsPalette palette,
        StatisticsDay selected, Action<StatisticsDay> select)
    {
        const int plotHeight = 148;
        const int plotTop = 23;
        var labels = data.Labels;
        var chart = new StackPanel { Spacing = 6 };
        chart.Children.Add(StatisticsText(labels["StatsDailyLongest"], 18, emphasis: true));
        string breaks = data.Days.Any(day => day.LongestSeconds > 0 || day.CompletedBreaks > 0)
            ? string.Format(labels["StatsBreakCount"], data.CompletedBreaks) : "—";
        chart.Children.Add(StatisticsText(labels["StatsCompletedBreaks"] + "  " + breaks, foreground: palette.Positive));
        string ShortMinutes(int minutes) => minutes + " " + labels["SettingsMinuteUnit"];
        chart.Children.Add(StatisticsText("┄  " + labels["StatsCurrentInterval"] + "  " +
            ShortMinutes(data.ReminderMinutes), 12, foreground: palette.CautionText));

        int longest = data.Days.Max(day => day.LongestSeconds);
        int interval = data.ReminderMinutes * 60;
        // Three equal divisions. Keep a readable baseline when values are short or empty.
        int tickMinutes = Math.Max(20, (int)Math.Ceiling(Math.Max(longest, interval) / 3600.0) * 20);
        int ceiling = tickMinutes * 3 * 60;
        double Height(int seconds) => (double)seconds / ceiling * plotHeight;
        // The date button wraps the plot in 1 DIP of border and 2 DIP of padding.
        double Y(int seconds) => 4 + plotTop + plotHeight - Height(seconds);

        var frame = new Grid();
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ticks = new Canvas { IsHitTestVisible = false };
        frame.Children.Add(ticks);
        var gridLines = new Canvas { IsHitTestVisible = false };
        Grid.SetColumn(gridLines, 1);
        frame.Children.Add(gridLines);
        var lines = new List<Line>();
        void AddLine(int seconds, Brush tone, bool dashed)
        {
            var line = new Line { Y1 = Y(seconds), Y2 = Y(seconds), Stroke = tone, StrokeThickness = dashed ? 2 : 1 };
            if (dashed) line.StrokeDashArray = new DoubleCollection { 3, 3 };
            gridLines.Children.Add(line);
            lines.Add(line);
        }
        for (int tick = 0; tick <= 3; tick++)
        {
            int minutes = tick * tickMinutes;
            var label = StatisticsText(ShortMinutes(minutes), 10, foreground: palette.Secondary);
            Canvas.SetTop(label, Y(minutes * 60) - 7);
            ticks.Children.Add(label);
            AddLine(minutes * 60, palette.Frame, false);
        }
        AddLine(interval, palette.CautionFill, true);
        gridLines.SizeChanged += (_, args) =>
        {
            foreach (var line in lines) line.X2 = args.NewSize.Width;
        };

        var days = new Grid { Name = "StatisticsWeekBars", ColumnSpacing = 2 };
        AddStatisticsColumns(days, 7);
        Grid.SetColumn(days, 1);
        frame.Children.Add(days);
        for (int index = 0; index < data.Days.Length; index++)
        {
            var day = data.Days[index];
            bool highlighted = longest > 0 && day.LongestSeconds == longest;
            double height = day.LongestSeconds > 0 ? Math.Max(2, Height(day.LongestSeconds)) : 0;
            var content = new StackPanel { Spacing = 4 };
            var plot = new Grid { Height = plotTop + plotHeight + 1 };
            var bar = new Border
            {
                Height = height, Width = 20, CornerRadius = new CornerRadius(4, 4, 0, 0),
                Background = highlighted ? palette.CautionFill : palette.Bar,
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center
            };
            plot.Children.Add(bar);
            string amount = day.LongestSeconds >= 60
                ? ShortMinutes((int)Math.Round(day.LongestSeconds / 60.0, MidpointRounding.AwayFromZero))
                : day.LongestSeconds > 0 ? day.LongestSeconds + " " + labels["Seconds_n"] : "—";
            var value = StatisticsText(amount, 11, emphasis: highlighted,
                foreground: highlighted ? palette.CautionText : palette.Primary);
            value.TextAlignment = TextAlignment.Center;
            value.VerticalAlignment = VerticalAlignment.Bottom;
            value.Margin = new Thickness(0, 0, 0, height + 4);
            if (!day.Future) plot.Children.Add(value);
            content.Children.Add(plot);
            var dayName = StatisticsText(day.Label, 12, emphasis: day.Today);
            dayName.TextAlignment = TextAlignment.Center;
            content.Children.Add(dayName);
            if (!day.Future)
            {
                var breaksLabel = StatisticsText(string.Format(labels["StatsDayBreaks"], BreakCount(labels, day)), 11,
                    foreground: palette.Positive);
                breaksLabel.TextAlignment = TextAlignment.Center;
                content.Children.Add(breaksLabel);
            }
            var button = DateButton(data, day, selected, select, content, palette, palette.Transparent);
            AutomationProperties.SetHelpText(button, day.Longest);
            Grid.SetColumn(button, index);
            days.Children.Add(button);
        }
        chart.Children.Add(frame);
        if (longest == 0) chart.Children.Add(StatisticsText(labels["StatsEmpty"], 12, foreground: palette.Secondary));
        return chart;
    }

    private static StackPanel BuildCalendar(StatisticsSnapshot data, StatisticsPalette palette,
        StatisticsDay selected, Action<StatisticsDay> select)
    {
        var root = new StackPanel { Spacing = 10 };
        var grid = new Grid { Name = "StatisticsCalendar", ColumnSpacing = 4, RowSpacing = 4 };
        AddStatisticsColumns(grid, 7);
        int calendarRows = (data.Offset + data.Days.Length + 6) / 7;
        for (int row = 0; row <= calendarRows; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int column = 0; column < data.Weekdays.Length; column++)
        {
            var header = StatisticsText(data.Weekdays[column], 12, foreground: palette.Secondary);
            header.TextAlignment = TextAlignment.Center;
            Grid.SetColumn(header, column);
            grid.Children.Add(header);
        }
        for (int index = 0; index < data.Days.Length; index++)
        {
            var day = data.Days[index];
            int tier = CalendarTier(day.LongestSeconds);
            var label = StatisticsText(day.Label, 14, emphasis: day.Today, foreground: palette.CellText[tier]);
            label.TextAlignment = TextAlignment.Center;
            var cell = new StackPanel { Padding = new Thickness(0, 7, 0, 7) };
            cell.Children.Add(label);
            if (palette.HighContrast && day.LongestSeconds > 0)
            {
                var duration = StatisticsText(day.Longest, 10, foreground: palette.CellText[tier]);
                duration.TextAlignment = TextAlignment.Center;
                cell.Children.Add(duration);
            }
            var button = DateButton(data, day, selected, select, cell, palette, palette.Cells[tier]);
            button.Tag = tier;
            Grid.SetColumn(button, (index + data.Offset) % 7);
            Grid.SetRow(button, (index + data.Offset) / 7 + 1);
            grid.Children.Add(button);
        }
        root.Children.Add(grid);
        var legend = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        AddStatisticsColumns(legend, 2);
        legend.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        legend.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string unit = " " + data.Labels["SettingsMinuteUnit"];
        string[] keys = [data.Labels["StatsNoRecord"], "≤ 20" + unit, "20–40" + unit, "> 40" + unit];
        for (int tier = 0; tier < keys.Length; tier++)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            item.Children.Add(new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(2),
                Background = palette.Cells[tier], BorderBrush = palette.Frame, BorderThickness = new Thickness(1) });
            item.Children.Add(StatisticsText(keys[tier], 12, foreground: palette.Secondary));
            Grid.SetColumn(item, tier % 2);
            Grid.SetRow(item, tier / 2);
            legend.Children.Add(item);
        }
        root.Children.Add(legend);
        return root;
    }

    private static int CalendarTier(int seconds) => seconds switch
    {
        <= 0 => 0,
        <= 20 * 60 => 1,
        <= 40 * 60 => 2,
        _ => 3
    };

    private static RadioButton DateButton(StatisticsSnapshot data, StatisticsDay day, StatisticsDay selected,
        Action<StatisticsDay> select, UIElement content, StatisticsPalette palette, Brush background)
    {
        var control = new RadioButton
        {
            Style = (Style)Application.Current.Resources["StatisticsDayStyle"], GroupName = "StatisticsDates",
            Content = content, CommandParameter = day, Background = background, IsEnabled = !day.Future,
            IsChecked = day == selected, BorderThickness = new Thickness(1),
            BorderBrush = day == selected ? palette.Primary : palette.HighContrast ? palette.Frame : palette.Transparent
        };
        string description = day.Detail + (day.Today ? " · " + data.Labels["today"] : "") +
            (day.Future ? "" : " · " + data.Labels["StatsLongest"] + " " + day.Longest +
                " · " + data.Labels["StatsCompletedBreaks"] + " " + BreakCount(data.Labels, day));
        ToolTipService.SetToolTip(control, description);
        AutomationProperties.SetName(control, description);
        control.Checked += (_, _) =>
        {
            control.BorderBrush = palette.Primary;
            select(day);
        };
        control.Unchecked += (_, _) => control.BorderBrush = palette.HighContrast ? palette.Frame : palette.Transparent;
        return control;
    }

    private Button StatisticsPeriodButton(string content, string label, string command, bool enabled)
    {
        var button = new Button { Content = content, IsEnabled = enabled, MinHeight = 32 };
        if (command != "today") button.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets");
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += async (_, _) => await Request("statisticsPeriod", StatisticsPage, value: command);
        return button;
    }

    private static StackPanel BuildMetricChart(StatisticsSnapshot data, int metric, StatisticsDay selected,
        Action<StatisticsDay> select)
    {
        var panel = new StackPanel { Spacing = 7 };
        var grid = new Grid { Name = "StatisticsMetricChart", ColumnSpacing = 4, RowSpacing = 4 };
        AddStatisticsColumns(grid, 7);
        double maximum = data.Days.Max(day => day.Values[metric]);
        int headerRows = data.Month ? 1 : 0;
        int rows = (data.Offset + data.Days.Length + 6) / 7;
        for (int row = 0; row < rows + headerRows; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (data.Month)
        {
            for (int column = 0; column < data.Weekdays.Length; column++)
            {
                var header = StatisticsText(data.Weekdays[column], 12);
                header.TextAlignment = TextAlignment.Center;
                Grid.SetColumn(header, column);
                grid.Children.Add(header);
            }
        }

        var dayButtons = new List<(ToggleButton Button, StatisticsDay Day)>();
        for (int index = 0; index < data.Days.Length; index++)
        {
            var day = data.Days[index];
            var content = new StackPanel { Spacing = 3 };
            double fraction = maximum > 0 ? day.Values[metric] / maximum : 0;
            if (!data.Month)
            {
                content.Children.Add(new Border { Height = 67, Child = new Border
                {
                    Style = (Style)Application.Current.Resources["StatisticsBarStyle"],
                    Height = fraction > 0 ? Math.Max(3, 65 * fraction) : 0, VerticalAlignment = VerticalAlignment.Bottom,
                    Width = 16, HorizontalAlignment = HorizontalAlignment.Center
                } });
            }
            var label = StatisticsText(day.Label, 12, emphasis: day.Today);
            label.TextAlignment = TextAlignment.Center;
            content.Children.Add(label);
            if (data.Month) content.Children.Add(new ProgressBar
            {
                MinHeight = 4, Maximum = 1, Value = fraction, IsHitTestVisible = false
            });
            else if (day.Future) content.Opacity = 0.45;
            var button = new ToggleButton
            {
                MinWidth = 0, Padding = new Thickness(2, 4, 2, 4), IsEnabled = !day.Future,
                IsChecked = day == selected, Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            string description = day.Detail + (day.Today ? " · " + data.Labels["today"] : "") +
                (day.Future ? "" : " · " + day.Amounts[metric]);
            AutomationProperties.SetName(button, description);
            ToolTipService.SetToolTip(button, description);
            button.Click += (_, _) =>
            {
                foreach (var cell in dayButtons) cell.Button.IsChecked = cell.Day == day;
                select(day);
            };
            dayButtons.Add((button, day));
            Grid.SetColumn(button, (index + data.Offset) % 7);
            Grid.SetRow(button, (index + data.Offset) / 7 + headerRows);
            grid.Children.Add(button);
        }

        panel.Children.Add(grid);
        panel.Children.Add(StatisticsText(maximum > 0
            ? data.Labels["StatsHighest"] + " " + data.Days.First(day => day.Values[metric] == maximum).Amounts[metric]
            : data.Labels["StatsEmpty"], 12));
        return panel;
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
        Brush[] Cells, Brush[] CellText, bool HighContrast = false)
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
                return new(window, window, text, text, text, text, text, text, text, text,
                    [window, window, window, window], [text, text, text, text], HighContrast: true);
            }
            if (dark)
            {
                var primary = Solid(0xF0F4F7);
                var blue = Solid(0x83CAF0);
                var amber = Solid(0xF2B982);
                var darkInk = Solid(0x07131C);
                return new(Solid(0x14181D), Solid(0x202930), primary, Solid(0xACBBC9), Solid(0x354451),
                    blue, blue, amber, amber, Solid(0x85D6BC),
                    [Solid(0x263442), Solid(0x2E5873), Solid(0x4687A3), Solid(0x83CAF0)],
                    [primary, primary, darkInk, darkInk]);
            }
            var ink = Solid(0x18242D);
            return new(Solid(0xF9F9F9), Solid(0xFFFFFF), ink, Solid(0x485A67), Solid(0xD5DFE6),
                Solid(0x397FA4), Solid(0x1E6085), Solid(0xAC6327), Solid(0x854617), Solid(0x236F57),
                [Solid(0xEEF2F5), Solid(0xCFE5EF), Solid(0xA4CDDF), Solid(0x80B4CB)], [ink, ink, ink, ink]);
        }
    }

    private async Task VerifyStatisticsPage()
    {
        shellRoot.UpdateLayout();
        if (snapshot.Statistics is not { Month: false, Days.Length: 7, Totals.Length: 4 } week ||
            FindVisual(pageBody, "StatisticsWeekBars") is not Grid { Children.Count: 7 } bars ||
            bars.Children.OfType<RadioButton>().Count() != 7 || week.ReminderMinutes < 1)
            throw new InvalidOperationException("The WinUI statistics week did not mount.");
        if (!new[] { 0, 1, 1200, 1201, 2400, 2401 }.Select(CalendarTier).SequenceEqual(new[] { 0, 1, 1, 2, 2, 3 }))
            throw new InvalidOperationException("The monthly color scale changed its fixed time boundaries.");
        if (FindVisual(pageBody, "StatisticsTimeline") is not StackPanel timeline ||
            pageBody.Children[1] is not Border topCard || topCard.Child != timeline)
            throw new InvalidOperationException("The daily timeline must be the first statistics card.");
        string today = week.Days.Single(day => day.Today).Date;
        if ((await Request("statisticsTimeline", StatisticsPage, value: today))?.Timeline?.Date != today)
            throw new InvalidOperationException("The daily timeline did not load the selected date.");

        var past = await Request("statisticsPeriod", StatisticsPage, value: "previous");
        if (past?.Statistics is not { CanNext: true } previous || previous.Days[^1].Date.CompareTo(week.Days[0].Date) >= 0)
            throw new InvalidOperationException("The previous statistics period did not load.");

        var response = await Request("statisticsPeriod", StatisticsPage, value: "month");
        shellRoot.UpdateLayout();
        if (response?.Statistics is not { Month: true, Days.Length: >= 28 and <= 31, CanNext: false } month ||
            FindVisual(pageBody, "StatisticsCalendar") is not Grid calendar ||
            calendar.Children.Count != month.Days.Length + 7 ||
            response.Fields.Select(field => field.Id).SequenceEqual(new[] { "exportStatistics", "exportStatisticsImage" }) == false)
            throw new InvalidOperationException("The WinUI statistics calendar or exports did not mount.");

        var dateButtons = calendar.Children.OfType<RadioButton>().ToArray();
        var lastDay = dateButtons.Last(button => button.IsEnabled);
        if (FindVisual(pageBody, "StatisticsDayDetail") is not TextBlock detail ||
            lastDay.IsChecked != true || !AutomationProperties.GetName(lastDay).StartsWith(detail.Text, StringComparison.Ordinal) ||
            dateButtons.Any(button => button.CommandParameter is not StatisticsDay day ||
                !Equals(button.Tag, CalendarTier(day.LongestSeconds)) || button.IsEnabled == day.Future))
            throw new InvalidOperationException("The statistics calendar did not select today's details.");
        var anotherDay = dateButtons.First(button => button.IsEnabled);
        anotherDay.IsChecked = true;
        if (anotherDay.CommandParameter is not StatisticsDay selectedDay ||
            FindVisual(pageBody, "StatisticsTimelineDate") is not TextBlock timelineDate ||
            timelineDate.Text != selectedDay.Detail ||
            !AutomationProperties.GetName(anotherDay).StartsWith(detail.Text, StringComparison.Ordinal))
            throw new InvalidOperationException("Selecting a calendar date did not update the details.");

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
                foreach (var day in dateButtons)
                {
                    var origin = day.TransformToVisual(scroll).TransformPoint(new Point());
                    if (origin.X < 0 || day.ActualWidth < 20 || origin.X + day.ActualWidth > scroll.ActualWidth + 1)
                        throw new InvalidOperationException("The statistics calendar is clipped.");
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
