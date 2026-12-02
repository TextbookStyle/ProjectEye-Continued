using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Windowing;
using Windows.Foundation;
using Windows.Graphics;

namespace ProjectEye.Settings;

public sealed partial class SettingsWindow
{
    private int statisticsMetric;

    private void RenderStatistics(StatisticsSnapshot data)
    {
        var labels = data.Labels;
        var period = new ComboBox { Name = "StatisticsPeriod", ItemsSource = new[] { labels["StatsWeek"], labels["StatsMonth"] },
            SelectedIndex = data.Month ? 1 : 0 };
        AutomationProperties.SetName(period, labels["StatsWeek"] + " / " + labels["StatsMonth"]);
        period.SelectionChanged += async (_, _) =>
            await Request("statisticsPeriod", StatisticsPage, value: period.SelectedIndex == 1 ? "month" : "week");

        var previous = StatisticsPeriodButton("\uE76B", labels["StatsPrevious"], "previous", data.CanPrevious);
        var next = StatisticsPeriodButton("\uE76C", labels["StatsNext"], "next", data.CanNext);
        var current = StatisticsPeriodButton(labels["StatsCurrent"], labels["StatsCurrent"], "today", true);
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(period);
        toolbar.Children.Add(previous);
        toolbar.Children.Add(next);
        toolbar.Children.Add(current);
        pageBody.Children.Add(toolbar);
        pageBody.Children.Add(StatisticsText(data.Title, 20, emphasis: true));

        if (!data.Recording) pageBody.Children.Add(StatisticsText(labels["StatsRecordingOff"]));

        var totals = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        AddStatisticsColumns(totals, 2);
        string[] titles = [.. data.Metrics, labels["StatsLongest"], labels["StatsAverage"]];
        string[] values = [.. data.Totals, data.Longest, data.Average];
        for (int index = 0; index < values.Length; index++)
        {
            if (index % 2 == 0) totals.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cell = new StackPanel { Spacing = 3 };
            cell.Children.Add(StatisticsText(titles[index]));
            cell.Children.Add(StatisticsText(values[index], 22, emphasis: true));
            var card = StatisticsCard(cell, 12);
            Grid.SetRow(card, index / 2);
            Grid.SetColumn(card, index % 2);
            totals.Children.Add(card);
        }
        pageBody.Children.Add(totals);

        var chart = new StackPanel { Spacing = 10 };
        var metric = new ComboBox { Name = "StatisticsMetric", ItemsSource = data.Metrics, SelectedIndex = statisticsMetric };
        AutomationProperties.SetName(metric, labels["StatsMetric"]);
        chart.Children.Add(StatisticsText(labels["StatsTrend"], 17, emphasis: true));
        chart.Children.Add(metric);
        var plot = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        chart.Children.Add(plot);
        var details = new TextBlock
        {
            Name = "StatisticsDayDetail", FontSize = 13, TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetLiveSetting(details, AutomationLiveSetting.Polite);
        chart.Children.Add(details);

        var selectedDay = data.Days.FirstOrDefault(day => day.Today) ??
            data.Days.Last(day => !day.Future);
        void SelectDay(StatisticsDay day)
        {
            selectedDay = day;
            details.Text = day.Detail + (day.Today ? " · " + labels["today"] : "") +
                "\n" + string.Join("  ·  ", data.Metrics.Zip(day.Amounts, (label, value) => label + " " + value)) +
                "\n" + labels["StatsLongest"] + " " + day.Longest + "  ·  " + labels["StatsAverage"] + " " + day.Average;
        }
        plot.Content = BuildStatisticsChart(data, statisticsMetric, selectedDay, SelectDay);
        metric.SelectionChanged += (_, _) =>
        {
            if (metric.SelectedIndex < 0) return;
            statisticsMetric = metric.SelectedIndex;
            plot.Content = BuildStatisticsChart(data, statisticsMetric, selectedDay, SelectDay);
        };
        SelectDay(selectedDay);
        pageBody.Children.Add(StatisticsCard(chart, 14));

        var interpretation = new StackPanel { Spacing = 5 };
        interpretation.Children.Add(StatisticsText(data.Insight, emphasis: true));
        interpretation.Children.Add(StatisticsText(labels["StatsTimingHint"], 13));
        pageBody.Children.Add(StatisticsCard(interpretation, 12));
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

    private static StackPanel BuildStatisticsChart(StatisticsSnapshot data, int metric, StatisticsDay selected,
        Action<StatisticsDay> select)
    {
        var panel = new StackPanel { Spacing = 7 };
        var grid = new Grid { Name = "StatisticsCalendar", ColumnSpacing = 4, RowSpacing = 4 };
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

    private static TextBlock StatisticsText(string content, int size = 14, bool emphasis = false) => new()
    {
        Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = emphasis ? FontWeights.SemiBold : FontWeights.Normal
    };

    private static Border StatisticsCard(UIElement content, int padding) => new()
    {
        Style = (Style)Application.Current.Resources["SettingsCardStyle"], Padding = new Thickness(padding), Child = content
    };

    private async Task VerifyStatisticsPage()
    {
        shellRoot.UpdateLayout();
        if (snapshot.Statistics is not { Month: false, Days.Length: 7, Totals.Length: 4 } week ||
            FindVisual(pageBody, "StatisticsCalendar") is not Grid { Children.Count: 7 })
            throw new InvalidOperationException("The WinUI statistics week did not mount.");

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

        var lastDay = calendar.Children.OfType<ToggleButton>().Last(button => button.IsEnabled);
        if (FindVisual(pageBody, "StatisticsDayDetail") is not TextBlock detail ||
            !AutomationProperties.GetName(lastDay).StartsWith(detail.Text.Split('\n')[0].Split(" · ")[0], StringComparison.Ordinal))
            throw new InvalidOperationException("The statistics calendar did not select today's details.");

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
                foreach (var day in calendar.Children.OfType<ToggleButton>())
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
