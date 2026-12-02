using Microsoft.Win32;
using Project1.UI.Controls;
using ProjectEye.Models;
using ProjectEye.ViewModels;
using System;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ProjectEye.Views
{
    /// <summary>
    /// OptionsWindow.xaml 的交互逻辑
    /// </summary>
    public partial class OptionsWindow : Project1UIWindow
    {
        private readonly DispatcherTimer quickStartTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private bool quickStartFinishing;

        public OptionsWindow()
        {
            InitializeComponent();
            quickStartTimer.Tick += (sender, args) => RefreshQuickStart();
            Closed += (sender, args) => quickStartTimer.Stop();
        }

        private void QuickStartVisibility_Changed(object sender, DependencyPropertyChangedEventArgs e) => RefreshQuickStart();

        private void QuickStartExpansion_Changed(object sender, RoutedEventArgs e) => RefreshQuickStart();

        private void RefreshQuickStart()
        {
            if (QuickStartGuide?.IsVisible == true && QuickStartGuide.IsExpanded && QuickStartMode != null &&
                DataContext is OptionsViewModel model)
            {
                if (quickStartFinishing && !model.HasSaveError)
                {
                    quickStartFinishing = false;
                    QuickStartGuide.IsExpanded = false;
                    return;
                }
                QuickStartState.Text = model.QuickStartStatus;
                var state = model.QuickStartPractice;
                var feedback = model.QuickStartFeedback;
                QuickStartFeedback.Text = feedback;
                QuickStartFeedback.Visibility = feedback == null ? Visibility.Collapsed : Visibility.Visible;
                bool canFinish = state == ReminderPracticeState.Completed || state == ReminderPracticeState.Skipped;
                QuickStartPractice.Visibility = QuickStartHint.Visibility = state == ReminderPracticeState.Open || canFinish
                    ? Visibility.Collapsed : Visibility.Visible;
                QuickStartConfirmation.Visibility = canFinish ? Visibility.Visible : Visibility.Collapsed;
                QuickStartMode.SelectedIndex = model.Model.UseCompactReminder ? 1 : 0;
                quickStartTimer.Start();
            }
            else quickStartTimer.Stop();
        }

        private void QuickStartPractice_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is OptionsViewModel model) model.TryPracticeReminder();
            RefreshQuickStart();
        }

        private void QuickStartMode_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is OptionsViewModel model && QuickStartMode.SelectedIndex >= 0 &&
                model.Model.UseCompactReminder != (QuickStartMode.SelectedIndex == 1))
                model.Model.UseCompactReminder = QuickStartMode.SelectedIndex == 1;
        }

        private void QuickStartFinish_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataContext is OptionsViewModel model)) return;
            quickStartFinishing = !model.CompleteQuickStart();
            if (!quickStartFinishing) QuickStartGuide.IsExpanded = false;
        }

        private void ChooseSound_Click(object sender, RoutedEventArgs e)
        {
            var setting = (FileSetting)((FrameworkElement)sender).DataContext;
            var file = ChooseFile(setting, "Lang_SettingsChooseAudio", "Lang_SettingsWavFilter", ".wav");
            if (file != null) setting.Path = file;
        }

        private void ChooseImage_Click(object sender, RoutedEventArgs e)
        {
            var setting = (FileSetting)((FrameworkElement)sender).DataContext;
            var file = ChooseFile(setting, "Lang_SettingsChooseImage", "Lang_SettingsImageFilter", ".png");
            if (file != null) SetImage(setting, file);
        }

        private void SetImage(FileSetting setting, string file)
        {
            try
            {
                using (var source = File.OpenRead(file))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.StreamSource = source;
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 64;
                    image.EndInit();
                }
                setting.Path = file;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is FormatException || error is NotSupportedException || error is ArgumentException)
            {
                (DataContext as OptionsViewModel)?.ShowImageSelectionError();
            }
        }

        private string ChooseFile(FileSetting setting, string titleKey, string filterKey, string defaultExtension)
        {
            var dialog = new OpenFileDialog
            {
                Title = (string)Application.Current.FindResource(titleKey),
                Filter = (string)Application.Current.FindResource(filterKey),
                DefaultExt = defaultExtension,
                CheckFileExists = true,
                Multiselect = false
            };
            if (File.Exists(setting.Path))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(setting.Path);
                dialog.FileName = setting.FileName;
            }
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            (DataContext as OptionsViewModel)?.RefreshPreview();
        }

        private void SettingChanged(object sender, DataTransferEventArgs e)
        {
            (DataContext as OptionsViewModel)?.QueueSettingsChange();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!e.Cancel) (DataContext as OptionsViewModel)?.SavePendingChanges();
        }

        protected override void OnClosed(EventArgs e)
        {
            (DataContext as OptionsViewModel)?.ReminderPreview.Dispose();
            base.OnClosed(e);
        }
    }
}
