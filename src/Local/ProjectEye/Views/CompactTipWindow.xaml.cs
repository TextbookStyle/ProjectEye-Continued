using ProjectEye.Core;
using System;
using System.Windows;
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
