using ProjectEye.Core;
using ProjectEye.ViewModels;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProjectEye.Views
{
    public partial class CompactTipWindow : Window
    {
        private bool positionPending;

        public CompactTipWindow()
        {
            InitializeComponent();
            SizeChanged += (sender, args) => Position();
        }

        internal void PreparePractice()
        {
            SetResourceReference(TitleProperty, "Lang_QuickStartPractice");
            ReminderTitle.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStartPractice");
            ReminderMessage.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStartPracticePrompt");
            WaitingLabel.Visibility = Visibility.Collapsed;
            CountdownLabel.Visibility = Visibility.Collapsed;
            ChoiceButtons.Visibility = Visibility.Visible;

            int remaining = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
            Action complete = () =>
            {
                timer.Stop();
                ChoiceButtons.Visibility = Visibility.Collapsed;
                CountdownLabel.Visibility = Visibility.Collapsed;
                ReminderMessage.SetResourceReference(TextBlock.TextProperty, "Lang_QuickStartPracticeDone");
                timer.Interval = TimeSpan.FromSeconds(2);
                timer.Start();
            };

            timer.Tick += (sender, args) =>
            {
                if (remaining == 0) Close();
                else if (--remaining == 0) complete();
                else CountdownNumber.Text = remaining.ToString();
            };
            Closed += (sender, args) => timer.Stop();
            SkipButton.Command = new Command(_ => complete());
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
