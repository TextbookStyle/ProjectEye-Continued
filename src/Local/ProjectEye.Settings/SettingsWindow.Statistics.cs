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
        var selectedDay = data.Days.Single(day => day.Date == data.SelectedDate);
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
        if (!data.Recording)
            timeline.Children.Add(StatisticsText(labels["StatsRecordingOff"], foreground: palette.Secondary));

        var dates = new StackPanel { Spacing = 8 };
        var dateCardTitle = StatisticsText(labels["StatsCalendarDate"], 16, emphasis: true);
        var returnToday = new Button { Name = "StatisticsReturnToday", Content = labels["StatsReturnToday"] };
        returnToday.Click += async (_, _) => await Request("statisticsPeriod", StatisticsPage, value: "today");
        var calendarHeader = new Grid { ColumnSpacing = 6 };
        calendarHeader.ColumnDefinitions.Add(new ColumnDefinition());
        calendarHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dateCardTitle.VerticalAlignment = VerticalAlignment.Center;
        calendarHeader.Children.Add(dateCardTitle);
        Grid.SetColumn(returnToday, 1);
        calendarHeader.Children.Add(returnToday);
        dates.Children.Add(calendarHeader);
        var timelineCard = StatisticsCard(timeline, 14, palette);
        var dateCard = StatisticsCard(dates, 12, palette);
        var upper = new Grid { Name = "StatisticsDaySection", ColumnSpacing = 10, RowSpacing = 10 };
        upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        upper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        upper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        upper.Children.Add(timelineCard);
        upper.Children.Add(dateCard);
        Grid.SetColumnSpan(timelineCard, 2);
        Grid.SetRow(dateCard, 1);
        Grid.SetColumnSpan(dateCard, 2);
        upper.SizeChanged += (_, args) =>
        {
            bool wide = args.NewSize.Width >= 650;
            upper.ColumnDefinitions[1].Width = new GridLength(wide ? 306 : 0);
            Grid.SetColumnSpan(timelineCard, wide ? 1 : 2);
            Grid.SetColumn(dateCard, wide ? 1 : 0);
            Grid.SetRow(dateCard, wide ? 0 : 1);
            Grid.SetColumnSpan(dateCard, wide ? 1 : 2);
        };
        pageBody.Children.Add(upper);

        var week = new StackPanel { Spacing = 8 };
        week.Children.Add(StatisticsText(labels["StatsWeek"], 20, emphasis: true));
        var range = StatisticsText(data.Title, 16, emphasis: true, foreground: palette.Secondary);
        range.Name = "StatisticsWeekRange";
        week.Children.Add(range);
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        navigation.Children.Add(StatisticsPeriodButton("\uE76B", labels["StatsPrevious"], "previous", data.CanPrevious));
        navigation.Children.Add(StatisticsPeriodButton(labels["StatsCurrent"], labels["StatsCurrent"], "today", true));
        navigation.Children.Add(StatisticsPeriodButton("\uE76C", labels["StatsNext"], "next", data.CanNext));
        week.Children.Add(navigation);

        var details = new StackPanel { Name = "StatisticsDayDetails", Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        var detailDate = StatisticsText("", 16, emphasis: true);
        detailDate.Name = "StatisticsDayDetail";
        var detailDuration = StatisticsText("", 22, emphasis: true, foreground: palette.CautionText);
        detailDuration.Name = "StatisticsLongestWarning";
        var detailAverage = StatisticsText("", foreground: palette.Secondary);
        var detailBreaks = StatisticsText("", foreground: palette.Positive);
        foreach (var item in new[] { detailDate, detailDuration, detailAverage, detailBreaks })
            details.Children.Add(item);
        AutomationProperties.SetLiveSetting(detailDate, AutomationLiveSetting.Polite);

        void SelectCalendarDate(DateTime date)
        {
            string key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (key == selectedDay.Date) return;
            var datesGrid = FindVisual(pageBody, "StatisticsWeekBars") as Grid;
            var bar = datesGrid?.Children.OfType<RadioButton>()
                .FirstOrDefault(button => button.CommandParameter is StatisticsDay day && day.Date == key);
            if (bar != null) bar.IsChecked = true;
            else _ = Request("statisticsSelectDate", StatisticsPage, value: key);
        }
        var calendar = new StatisticsCalendar(data, palette, SelectCalendarDate);
        dates.Children.Add(calendar.View);
        int timelineRequest = 0;
        async Task ShowTimeline(StatisticsDay day)
        {
            int request = ++timelineRequest;
            timelineDate.Text = day.Detail;
            timelineContent.Content = StatisticsText(labels["StatsTimelineLoading"], foreground: palette.Secondary);
            refreshTimeline.IsEnabled = false;
            var response = await Request("statisticsTimeline", StatisticsPage, value: day.Date);
            if (request != timelineRequest || !pageBody.Children.Contains(upper)) return;
            refreshTimeline.IsEnabled = true;
            timelineContent.Content = response?.Timeline is { } view && view.Date == day.Date
                ? BuildTimeline(view, labels, palette)
                : StatisticsText(labels["StatsTimelineUnavailable"], foreground: palette.Secondary);
        }

        void SelectDay(StatisticsDay day)
        {
            selectedDay = day;
            calendar.Select(DateTime.ParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture));
            detailDate.Text = day.Detail + (day.Today ? " · " + labels["today"] : "");
            detailDuration.Text = labels["StatsLongest"] + "  " + day.Longest;
            detailAverage.Text = labels["StatsAverage"] + "  " + day.Average;
            detailBreaks.Text = labels["StatsCompletedBreaks"] + "  " + BreakCount(labels, day);
            FrameworkElementAutomationPeer.FromElement(detailDate)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            _ = ShowTimeline(day);
        }

        var plot = BuildWeek(data, palette, selectedDay, SelectDay);
        week.Children.Add(plot);
        week.Children.Add(details);
        pageBody.Children.Add(StatisticsCard(week, 14, palette));

        refreshTimeline.Click += async (_, _) => await ShowTimeline(selectedDay);
        SelectDay(selectedDay);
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
            FindVisual(pageBody, "StatisticsWeekBars") is not Grid { Children.Count: 7 } ||
            FindVisual(pageBody, "StatisticsDaySection") is not Grid upper || pageBody.Children[1] != upper ||
            FindVisual(pageBody, "StatisticsLongestWarning") is not TextBlock { Foreground: SolidColorBrush warning } ||
            (!new AccessibilitySettings().HighContrast && warning.Color.R <= warning.Color.B) ||
            snapshot.Fields.Length != 0)
            throw new InvalidOperationException("The calendar, timeline and weekly chart did not mount.");

        Grid CalendarDays() => (Grid)FindVisual(pageBody, "StatisticsCalendarDays")!;
        void VerifyMonth(DateTime date)
        {
            var culture = CultureInfo.GetCultureInfo(week.Culture);
            var heading = (TextBlock)FindVisual(pageBody, "StatisticsCalendarMonth")!;
            if (heading.Text != date.ToString("Y", culture) ||
                CalendarDays().Children.OfType<RadioButton>().Count() != DateTime.DaysInMonth(date.Year, date.Month))
                throw new InvalidOperationException("The displayed month or its day cells are out of sync.");
        }

        async Task WaitForDate(string expected)
        {
            for (int attempt = 0; attempt < 40 && snapshot.Statistics?.SelectedDate != expected; attempt++)
                await Task.Delay(50);
            shellRoot.UpdateLayout();
            if (snapshot.Statistics?.SelectedDate != expected ||
                FindVisual(pageBody, "StatisticsTimelineDate") is not TextBlock selectedDay ||
                selectedDay.Text != snapshot.Statistics.Days.Single(day => day.Date == expected).Detail)
                throw new InvalidOperationException("Selecting a date did not update the timeline and week.");
        }

        void Invoke(string name) =>
            ((IInvokeProvider)new ButtonAutomationPeer((Button)FindVisual(pageBody, name)!)).Invoke();

        DateTime today = DateTime.ParseExact(week.SelectedDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        VerifyMonth(today);
        if ((await Request("statisticsTimeline", StatisticsPage, value: week.SelectedDate))?.Timeline?.Date != week.SelectedDate)
            throw new InvalidOperationException("The daily timeline did not load the selected date.");

        var past = await Request("statisticsPeriod", StatisticsPage, value: "previous");
        if (past?.Statistics is not { CanNext: true } previous || previous.Days[^1].Date.CompareTo(week.Days[0].Date) >= 0)
            throw new InvalidOperationException("The previous week did not load.");
        await Request("statisticsPeriod", StatisticsPage, value: "today");
        await WaitForDate(week.SelectedDate);
        VerifyMonth(today);

        Invoke("StatisticsPreviousMonth");
        await Task.Delay(100);
        shellRoot.UpdateLayout();
        VerifyMonth(today.AddMonths(-1));
        if (snapshot.Statistics?.SelectedDate != week.SelectedDate)
            throw new InvalidOperationException("Browsing a month should leave the selected day intact.");
        var earlierDay = CalendarDays().Children.OfType<RadioButton>().First();
        earlierDay.IsChecked = true;
        await WaitForDate(((DateTime)earlierDay.Tag).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Invoke("StatisticsReturnToday");
        await WaitForDate(week.SelectedDate);
        VerifyMonth(today);

        // May 2021 spans six rows in a Monday-first calendar.
        await Request("statisticsSelectDate", StatisticsPage, value: "2021-05-31");
        await WaitForDate("2021-05-31");
        if (CalendarDays().RowDefinitions.Count != 7)
            throw new InvalidOperationException("The calendar omitted the sixth date row.");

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
                var picker = (StackPanel)FindVisual(pageBody, "StatisticsDatePicker")!;
                upper = (Grid)FindVisual(pageBody, "StatisticsDaySection")!;
                var origin = picker.TransformToVisual(scroll).TransformPoint(new Point());
                bool sideBySide = Grid.GetColumn((FrameworkElement)upper.Children[1]) == 1;
                if (origin.X < 0 || origin.X + picker.ActualWidth > scroll.ActualWidth + 1 ||
                    sideBySide != (upper.ActualWidth >= 650))
                    throw new InvalidOperationException("The date picker is clipped or did not reflow.");
                foreach (var cell in CalendarDays().Children.OfType<RadioButton>())
                {
                    var position = cell.TransformToVisual(picker).TransformPoint(new Point());
                    if (position.X < -1 || position.X + cell.ActualWidth > picker.ActualWidth + 1 ||
                        position.Y + cell.ActualHeight > picker.ActualHeight + 1)
                        throw new InvalidOperationException("A calendar date is outside the picker.");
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
