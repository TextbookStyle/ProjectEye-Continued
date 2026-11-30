using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ProjectEye.Views
{
    public partial class TimeWheel : UserControl
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(int), typeof(TimeWheel), new FrameworkPropertyMetadata(0,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnWheelChanged));

        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
            nameof(Minimum), typeof(int), typeof(TimeWheel), new PropertyMetadata(0, OnWheelChanged));

        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
            nameof(Maximum), typeof(int), typeof(TimeWheel), new PropertyMetadata(1439, OnWheelChanged));

        public static readonly DependencyProperty IsDurationProperty = DependencyProperty.Register(
            nameof(IsDuration), typeof(bool), typeof(TimeWheel), new PropertyMetadata(false, OnWheelChanged));

        public static readonly DependencyProperty UsesSecondsProperty = DependencyProperty.Register(
            nameof(UsesSeconds), typeof(bool), typeof(TimeWheel), new PropertyMetadata(false, OnWheelChanged));

        public static readonly DependencyProperty AllowsUnlimitedProperty = DependencyProperty.Register(
            nameof(AllowsUnlimited), typeof(bool), typeof(TimeWheel), new PropertyMetadata(false, OnWheelChanged));

        public static readonly DependencyProperty PresetsProperty = DependencyProperty.Register(
            nameof(Presets), typeof(IReadOnlyList<int>), typeof(TimeWheel), new PropertyMetadata(null, OnWheelChanged));

        private int majorWheelDelta;
        private int minorWheelDelta;
        private int lastFiniteValue = 30;

        public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
        public int Minimum { get => (int)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
        public int Maximum { get => (int)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
        public bool IsDuration { get => (bool)GetValue(IsDurationProperty); set => SetValue(IsDurationProperty, value); }
        public bool UsesSeconds { get => (bool)GetValue(UsesSecondsProperty); set => SetValue(UsesSecondsProperty, value); }
        public bool AllowsUnlimited { get => (bool)GetValue(AllowsUnlimitedProperty); set => SetValue(AllowsUnlimitedProperty, value); }
        public IReadOnlyList<int> Presets { get => (IReadOnlyList<int>)GetValue(PresetsProperty); set => SetValue(PresetsProperty, value); }

        private bool CanChooseUnlimited => IsDuration && AllowsUnlimited;
        private bool IsUnlimited => CanChooseUnlimited && Value == 0;
        private int FiniteMinimum => CanChooseUnlimited ? Math.Max(1, Minimum) : Minimum;
        private int UpperBound => Math.Max(FiniteMinimum, Maximum);
        private int Current => Math.Min(UpperBound, Math.Max(FiniteMinimum, IsUnlimited ? lastFiniteValue : Value));

        public TimeWheel()
        {
            InitializeComponent();
            RefreshWheel();
        }

        private static void OnWheelChanged(DependencyObject control, DependencyPropertyChangedEventArgs args) =>
            ((TimeWheel)control).RefreshWheel();

        private void RefreshWheel()
        {
            if (UnlimitedChoice == null) return;

            if (CanChooseUnlimited && !IsUnlimited) lastFiniteValue = Current;

            MajorColumn.Visibility = ClockSeparator.Visibility = IsDuration ? Visibility.Collapsed : Visibility.Visible;
            MinorColumn.Width = IsDuration ? 78 : 60;
            PresetGroup.Visibility = IsDuration && Presets?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UnlimitedChoice.Visibility = CanChooseUnlimited ? Visibility.Visible : Visibility.Collapsed;
            UnlimitedChoice.SetResourceReference(BackgroundProperty, IsUnlimited ? "SettingsSelectedBrush" : "SettingsBackgroundBrush");
            MinorSelection.SetResourceReference(Border.BackgroundProperty, IsUnlimited ? "SettingsBackgroundBrush" : "SettingsSelectedBrush");
            FiniteChoice.Visibility = IsUnlimited ? Visibility.Visible : Visibility.Collapsed;
            MinorCurrent.Visibility = IsUnlimited ? Visibility.Hidden : Visibility.Visible;
            MinorUnits.SetResourceReference(TextBlock.TextProperty, IsDuration && UsesSeconds ? "Lang_Seconds" : "Lang_Minutes");

            RefreshSummary();
            if (!IsDuration) ShowColumn(true, MajorPrevious, MajorCurrent, MajorNext);
            ShowColumn(false, MinorPrevious, MinorCurrent, MinorNext);
        }

        private void RefreshSummary()
        {
            if (IsUnlimited) SelectedTime.SetResourceReference(TextBlock.TextProperty, "Lang_WheelUnlimited");
            else SelectedTime.Text = IsDuration ? Current.ToString() : $"{Current / 60:00}:{Current % 60:00}";

            if (IsDuration && !IsUnlimited)
            {
                SelectedUnit.Visibility = Visibility.Visible;
                string unitKey = UsesSeconds
                    ? (Current == 1 ? "Lang_WheelSecond" : "Lang_WheelSeconds")
                    : (Current == 1 ? "Lang_WheelMinute" : "Lang_WheelMinutes");
                SelectedUnit.SetResourceReference(TextBlock.TextProperty, unitKey);
            }
            else
            {
                SelectedUnit.Visibility = Visibility.Collapsed;
                SelectedUnit.Text = string.Empty;
            }
        }

        private int GetPart(bool major) => IsDuration ? Current : major ? Current / 60 : Current % 60;

        private string FormatPart(int part) => part.ToString(IsDuration ? "0" : "00");

        private void ShowColumn(bool major, RepeatButton previous, TextBlock selected, RepeatButton next)
        {
            int value = GetPart(major);
            GetBounds(major, out int first, out int last);
            bool canMove = first < last;
            selected.Text = FormatPart(value);
            previous.Content = canMove ? FormatPart(Wrap(value - 1, first, last)) : string.Empty;
            next.Content = canMove ? FormatPart(Wrap(value + 1, first, last)) : string.Empty;
            previous.IsEnabled = next.IsEnabled = canMove;
        }

        private void GetBounds(bool major, out int first, out int last)
        {
            if (IsDuration)
            {
                first = FiniteMinimum;
                last = UpperBound;
                return;
            }

            int column = Current / 60 * 60;
            first = major ? Minimum / 60 : Math.Max(0, Minimum - column);
            last = major ? UpperBound / 60 : Math.Min(59, UpperBound - column);
        }

        private void Step(bool major, int delta)
        {
            GetBounds(major, out int first, out int last);
            int nextPart = Wrap(GetPart(major) + delta, first, last);
            int result = IsDuration ? nextPart : major ? nextPart * 60 + Current % 60 : Current / 60 * 60 + nextPart;
            SetCurrentValue(ValueProperty, Math.Min(UpperBound, Math.Max(FiniteMinimum, result)));
        }

        private static int Wrap(int value, int first, int last)
        {
            int count = last - first + 1;
            return first + ((value - first) % count + count) % count;
        }

        private void WheelStep_Click(object sender, RoutedEventArgs args)
        {
            var button = (RepeatButton)sender;
            Step(button == MajorPrevious || button == MajorNext, int.Parse((string)button.Tag));
        }

        private void Preset_Click(object sender, RoutedEventArgs args)
        {
            int value = (int)((Button)sender).DataContext;
            if (value >= FiniteMinimum && value <= UpperBound) SelectAndClose(value);
        }

        private void UnlimitedChoice_Click(object sender, RoutedEventArgs args) => SelectAndClose(0);

        private void FiniteChoice_Click(object sender, RoutedEventArgs args) => SelectAndClose(Current);

        private void SelectAndClose(int value)
        {
            SetCurrentValue(ValueProperty, value);
            ClosePicker();
        }

        private void ClosePicker()
        {
            PickerToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            PickerToggle.Focus();
        }

        private void Column_PreviewMouseWheel(object sender, MouseWheelEventArgs args)
        {
            if (sender == MajorColumn) HandleWheel(ref majorWheelDelta, args.Delta, true);
            else HandleWheel(ref minorWheelDelta, args.Delta, false);
            args.Handled = true;
        }

        private void HandleWheel(ref int remainder, int delta, bool major)
        {
            remainder += delta;
            int steps = remainder / Mouse.MouseWheelDeltaForOneLine;
            remainder %= Mouse.MouseWheelDeltaForOneLine;
            if (steps != 0) Step(major, -steps);
        }

        private void Picker_Opened(object sender, EventArgs args)
        {
            majorWheelDelta = minorWheelDelta = 0;
            (IsDuration ? MinorColumn : MajorColumn).Focus();
        }

        private void Picker_PreviewKeyDown(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape)
            {
                ClosePicker();
                args.Handled = true;
                return;
            }

            if (!MajorColumn.IsKeyboardFocusWithin && !MinorColumn.IsKeyboardFocusWithin) return;

            switch (args.Key)
            {
                case Key.Up:
                case Key.Down:
                    Step(MajorColumn.IsKeyboardFocusWithin, args.Key == Key.Up ? -1 : 1);
                    break;
                case Key.Left when !IsDuration:
                    MajorColumn.Focus();
                    break;
                case Key.Right when !IsDuration:
                    MinorColumn.Focus();
                    break;
                case Key.Enter:
                    if (IsUnlimited) SelectAndClose(Current);
                    else ClosePicker();
                    break;
                default:
                    return;
            }
            args.Handled = true;
        }
    }
}
