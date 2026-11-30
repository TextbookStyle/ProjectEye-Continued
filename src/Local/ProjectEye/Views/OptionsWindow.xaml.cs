using Microsoft.Win32;
using Project1.UI.Controls;
using ProjectEye.Models;
using ProjectEye.ViewModels;
using System;
using System.IO;
using System.Windows;

namespace ProjectEye.Views
{
    /// <summary>
    /// OptionsWindow.xaml 的交互逻辑
    /// </summary>
    public partial class OptionsWindow : Project1UIWindow
    {
        public OptionsWindow()
        {
            InitializeComponent();
        }

        private void ChooseSound_Click(object sender, RoutedEventArgs e)
        {
            var setting = (SoundSetting)((FrameworkElement)sender).DataContext;
            var dialog = new OpenFileDialog
            {
                Title = (string)Application.Current.FindResource("Lang_SettingsChooseAudio"),
                Filter = (string)Application.Current.FindResource("Lang_SettingsWavFilter"),
                DefaultExt = ".wav",
                CheckFileExists = true,
                Multiselect = false
            };
            if (File.Exists(setting.Path))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(setting.Path);
                dialog.FileName = setting.FileName;
            }
            if (dialog.ShowDialog(this) == true)
            {
                setting.Path = dialog.FileName;
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            (DataContext as OptionsViewModel)?.RefreshPreview();
        }

        protected override void OnClosed(EventArgs e)
        {
            (DataContext as OptionsViewModel)?.ReminderPreview.Dispose();
            base.OnClosed(e);
        }
    }
}
