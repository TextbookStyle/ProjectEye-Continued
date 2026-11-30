using ProjectEye.Core;
using System.Windows;

namespace ProjectEye.Views
{
    public partial class CompactTipWindow : Window
    {
        public CompactTipWindow()
        {
            InitializeComponent();
            SizeChanged += (sender, args) => Position();
        }

        internal void Position()
        {
            if (IsVisible && ActualWidth > 0 && ActualHeight > 0)
            {
                WindowManager.PositionCompactReminder(this);
            }
        }
    }
}
