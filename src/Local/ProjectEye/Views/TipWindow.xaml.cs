using Project1.UI.Controls;
using System.Windows;

namespace ProjectEye.Views
{
    /// <summary>
    /// TipWindow.xaml 的交互逻辑
    /// </summary>
    public partial class TipWindow : Project1UIWindow
    {
        public TipWindow()
        {
            InitializeComponent();
        }

        internal void SetLayout(UIElement layout)
        {
            ReminderLayout.Content = layout;
        }
    }
}
