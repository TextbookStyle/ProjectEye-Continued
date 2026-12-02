using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace ProjectEye.Settings;

public sealed partial class SettingsWindow
{
    private sealed class StatisticsCalendar
    {
        private static readonly DateTime EarliestMonth = new(1900, 1, 1);
        private readonly StatisticsPalette palette;
        private readonly CultureInfo culture;
        private readonly Action<DateTime> choose;
        private readonly Grid dayGrid = new() { Name = "StatisticsCalendarDays", ColumnSpacing = 2, RowSpacing = 2 };
        private readonly Dictionary<DateTime, RadioButton> dayButtons = new();
        private readonly TextBlock monthHeading;
        private readonly Button previous;
        private readonly Button next;
        private DateTime displayedMonth;
        private DateTime selectedDate;
        private bool updatingSelection;

        public StackPanel View { get; } = new() { Name = "StatisticsDatePicker", Spacing = 5 };

        public StatisticsCalendar(StatisticsSnapshot data, StatisticsPalette palette, Action<DateTime> choose)
        {
            this.palette = palette;
            this.choose = choose;
            culture = CultureInfo.GetCultureInfo(data.Culture);

            var toolbar = new Grid { ColumnSpacing = 4 };
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition());
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            previous = MonthButton("StatisticsPreviousMonth", "‹", data.Labels["StatsPreviousMonth"], -1);
            next = MonthButton("StatisticsNextMonth", "›", data.Labels["StatsNextMonth"], 1);
            monthHeading = StatisticsText("", 15, emphasis: true);
            monthHeading.Name = "StatisticsCalendarMonth";
            monthHeading.TextAlignment = TextAlignment.Center;
            monthHeading.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetLiveSetting(monthHeading, AutomationLiveSetting.Polite);
            toolbar.Children.Add(previous);
            Grid.SetColumn(monthHeading, 1);
            toolbar.Children.Add(monthHeading);
            Grid.SetColumn(next, 2);
            toolbar.Children.Add(next);
            View.Children.Add(toolbar);
            View.Children.Add(dayGrid);
            AddStatisticsColumns(dayGrid, 7);
        }

        public void Select(DateTime date)
        {
            selectedDate = date.Date;
            var month = MonthOf(selectedDate);
            if (month != displayedMonth)
                DrawMonth(month);
            else
                MarkSelectedDate();
        }

        private Button MonthButton(string name, string glyph, string label, int direction)
        {
            var button = new Button { Name = name, Content = glyph, MinWidth = 34, MinHeight = 32 };
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
            button.Click += (_, _) => DrawMonth(displayedMonth.AddMonths(direction));
            return button;
        }

        private void DrawMonth(DateTime month)
        {
            var today = DateTime.Today;
            displayedMonth = month;
            monthHeading.Text = month.ToString("Y", culture);
            FrameworkElementAutomationPeer.FromElement(monthHeading)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            previous.IsEnabled = month > EarliestMonth;
            next.IsEnabled = month < MonthOf(today);

            dayGrid.Children.Clear();
            dayGrid.RowDefinitions.Clear();
            dayButtons.Clear();
            int firstColumn = ((int)month.DayOfWeek + 6) % 7;
            int days = DateTime.DaysInMonth(month.Year, month.Month);
            int weeks = (firstColumn + days + 6) / 7;
            dayGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int row = 0; row < weeks; row++)
                dayGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });

            for (int column = 0; column < 7; column++)
            {
                var day = (DayOfWeek)((column + 1) % 7);
                var label = StatisticsText(culture.DateTimeFormat.GetShortestDayName(day), 12, foreground: palette.Secondary);
                label.TextAlignment = TextAlignment.Center;
                label.Margin = new Thickness(0, 2, 0, 5);
                Grid.SetColumn(label, column);
                dayGrid.Children.Add(label);
            }

            for (int index = 0; index < days; index++)
            {
                var date = month.AddDays(index);
                var label = StatisticsText(date.Day.ToString(culture), 14, emphasis: date == today);
                label.TextAlignment = TextAlignment.Center;
                label.Margin = new Thickness(0, 3, 0, 0);
                var cell = new RadioButton
                {
                    Style = (Style)Application.Current.Resources["StatisticsDayStyle"], Content = label,
                    GroupName = "StatisticsCalendarDates", Tag = date, IsEnabled = date <= today,
                    Background = palette.Transparent, BorderThickness = new Thickness(1)
                };
                AutomationProperties.SetName(cell, date.ToString("D", culture));
                cell.Checked += (_, _) =>
                {
                    if (!updatingSelection && date <= DateTime.Today) choose(date);
                };
                int slot = firstColumn + index;
                Grid.SetColumn(cell, slot % 7);
                Grid.SetRow(cell, slot / 7 + 1);
                dayGrid.Children.Add(cell);
                dayButtons.Add(date, cell);
            }
            MarkSelectedDate();
        }

        private void MarkSelectedDate()
        {
            updatingSelection = true;
            foreach (var (date, cell) in dayButtons)
            {
                bool selected = date == selectedDate;
                bool today = date == DateTime.Today;
                cell.IsChecked = selected;
                cell.Background = selected ? palette.Background : palette.Transparent;
                cell.BorderBrush = selected ? palette.Bar : today ? palette.Frame : palette.Transparent;
            }
            updatingSelection = false;
        }

        private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);
    }
}
