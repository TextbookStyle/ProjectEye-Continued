using ProjectEye.Core;
using Project1.UI.Cores;
using ProjectEye.ViewModels;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace ProjectEye.Views
{
    internal enum ReminderPracticeState
    {
        Ready, Open, Completed, Skipped, Interrupted, Expired, Unavailable
    }

    public partial class CompactTipWindow : Window
    {
        private bool positionPending;
        internal ReminderPracticeState PracticeState { get; private set; }

        public CompactTipWindow()
        {
            InitializeComponent();
            SizeChanged += (sender, args) => Position();
        }

        internal static FrameworkElement CreatePreview()
        {
            var sample = new CompactTipWindow();
            var card = (Border)sample.Content;
            sample.WaitingLabel.Visibility = Visibility.Collapsed;
            sample.CountdownLabel.Visibility = Visibility.Collapsed;
            sample.ChoiceButtons.Visibility = Visibility.Visible;
            sample.Content = null;
            sample.Close();

            card.Width = 330;
            card.HorizontalAlignment = HorizontalAlignment.Right;
            card.VerticalAlignment = VerticalAlignment.Bottom;
            card.Margin = new Thickness(0, 0, 14, 14);
            card.SetResourceReference(Border.BackgroundProperty, "SettingsCardBrush");
            card.SetResourceReference(TextElement.ForegroundProperty, "FontBrush");
            card.SetResourceReference(TextElement.FontFamilyProperty, SystemFonts.MessageFontFamilyKey);
            card.SetResourceReference(LanguageProperty, UIDefaultSetting.LanguageResourceKey);

            var desktop = new Grid { Width = 640, Height = 320 };
            desktop.SetResourceReference(Panel.BackgroundProperty, "SettingsBackgroundBrush");
            desktop.Children.Add(card);
            return desktop;
        }

        internal void PreparePractice()
        {
            PracticeState = ReminderPracticeState.Open;
            ShowActivated = true;
            Loaded += (sender, args) => RestButton.Focus();
            SetResourceReference(TitleProperty, "Lang_QuickStartPractice");
            ReminderTitle.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStartPractice");
            ReminderMessage.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStartPracticePrompt");
            RestButton.SetResourceReference(ContentControl.ContentProperty, "Lang_QuickStartPracticeBegin");
            WaitingLabel.Visibility = Visibility.Collapsed;
            CountdownLabel.Visibility = Visibility.Collapsed;
            ChoiceButtons.Visibility = Visibility.Visible;

            int remaining = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
            Action<ReminderPracticeState> complete = result =>
            {
                PracticeState = result;
                timer.Stop();
                ChoiceButtons.Visibility = Visibility.Collapsed;
                CountdownLabel.Visibility = Visibility.Collapsed;
                ReminderMessage.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStart" + result);
                timer.Interval = TimeSpan.FromSeconds(2);
                timer.Start();
            };

            timer.Tick += (sender, args) =>
            {
                if (remaining == 0)
                {
                    if (PracticeState == ReminderPracticeState.Open) PracticeState = ReminderPracticeState.Expired;
                    Close();
                }
                else if (--remaining == 0) complete(ReminderPracticeState.Completed);
                else CountdownNumber.Text = remaining.ToString();
            };
            Closed += (sender, args) => timer.Stop();
            SkipButton.Command = new Command(_ => complete(ReminderPracticeState.Skipped));
            RestButton.Command = new Command(_ =>
            {
                timer.Stop();
                remaining = 3;
                CountdownNumber.Text = remaining.ToString();
                ChoiceButtons.Visibility = Visibility.Collapsed;
                CountdownLabel.Visibility = Visibility.Visible;
                ReminderMessage.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStartPracticeRest");
                timer.Interval = TimeSpan.FromSeconds(1);
                timer.Start();
            });
            timer.Start();
        }

        internal void Position()
        {
            if (positionPending || !IsVisible) return;

            // Read the native bounds once WPF has applied the current content size.
            positionPending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                positionPending = false;
                if (IsVisible && ActualWidth > 0 && ActualHeight > 0)
                {
                    WindowManager.PositionCompactReminder(this);
                }
            }));
        }
    }
}
