using Microsoft.Win32;
using Project1.UI.Controls;
using Project1.UI.Cores;
using ProjectEye.Core;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using ProjectEye.ViewModels;
using System;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ProjectEye.Views
{
    /// <summary>
    /// OptionsWindow.xaml 的交互逻辑
    /// </summary>
    public partial class OptionsWindow : Project1UIWindow
    {
        private readonly DispatcherTimer quickStartTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        public OptionsWindow()
        {
            InitializeComponent();
            SettingsRoot.SizeChanged += (sender, args) => ArrangeWelcome();
            quickStartTimer.Tick += (sender, args) => RefreshWelcomeFeedback();
            var theme = (ThemeService)WindowManager.serviceCollection.GetInstance(typeof(ThemeService).FullName);
            theme.OnChangedTheme += RefreshSettingsPalette;
            SystemParameters.StaticPropertyChanged += HighContrastChanged;
            RefreshSettingsPalette(null, UIDefaultSetting.DefaultThemeName);
            Closed += (sender, args) =>
            {
                quickStartTimer.Stop();
                theme.OnChangedTheme -= RefreshSettingsPalette;
                SystemParameters.StaticPropertyChanged -= HighContrastChanged;
            };
        }

        private void HighContrastChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                RefreshSettingsPalette(null, UIDefaultSetting.DefaultThemeName);
        }

        private void RefreshSettingsPalette(string previous, string theme)
        {
            if (theme == "Dark" && !SystemParameters.HighContrast)
            {
                Resources["ThemeBrush"] = new SolidColorBrush(Color.FromRgb(0x83, 0xCA, 0xF0));
                Resources["FontBrush"] = new SolidColorBrush(Color.FromRgb(0xF0, 0xF4, 0xF7));
            }
            else
            {
                Resources.Remove("ThemeBrush");
                Resources.Remove("FontBrush");
            }
        }

        internal void OpenWelcome(bool firstLaunch = true)
        {
            if (!(DataContext is OptionsViewModel model)) return;
            if (firstLaunch && !model.ShouldShowWelcome) return;

            Sections.Visibility = Visibility.Collapsed;
            WelcomeView.Visibility = Visibility.Visible;
            ArrangeWelcome();
            int selected = model.Model.UseCompactReminder ? 1 : 0;
            if (WelcomeMode.SelectedIndex == selected) RefreshWelcomePreview();
            else WelcomeMode.SelectedIndex = selected;
            RefreshWelcomeFeedback();
            quickStartTimer.Start();
        }

        private void ReopenWelcome_Click(object sender, RoutedEventArgs e) => OpenWelcome(firstLaunch: false);

        private void ArrangeWelcome()
        {
            if (WelcomeView.Visibility != Visibility.Visible) return;
            var layout = new WelcomeLayout(SettingsRoot.ActualWidth, SettingsRoot.ActualHeight);
            WelcomeView.Margin = new Thickness(layout.Padding, 14, layout.Padding, 14);
            WelcomeView.MaxWidth = layout.ColumnWidth;
            WelcomeView.MaxHeight = layout.ColumnHeight;
            WelcomeView.VerticalAlignment = layout.Spacious ? VerticalAlignment.Center : VerticalAlignment.Stretch;
            WelcomeHeading.FontSize = layout.HeadingSize;
            WelcomePurpose.FontSize = layout.BodySize;
            WelcomeExample.FontSize = WelcomeHint.FontSize = WelcomeFeedback.FontSize = layout.DetailSize;
            WelcomePreviewFrame.Height = layout.PreviewHeight;
        }

        private void WelcomeMode_Changed(object sender, SelectionChangedEventArgs e) => RefreshWelcomePreview();

        private void RefreshWelcomePreview()
        {
            if (WelcomePreview == null || WelcomeMode.SelectedIndex < 0 || !(DataContext is OptionsViewModel model)) return;
            bool compact = WelcomeMode.SelectedIndex == 1;
            WelcomePreview.Source = model.CreateWelcomePreview(compact);
            WelcomePreviewError.Visibility = WelcomePreview.Source == null ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(WelcomePreview,
                (string)FindResource(compact ? "Lang_QuickStartCompact" : "Lang_QuickStartFullScreen"));
        }

        private void RefreshWelcomeFeedback()
        {
            if (!(DataContext is OptionsViewModel model)) return;
            var message = model.QuickStartFeedback;
            WelcomeFeedback.Text = message;
            WelcomeFeedback.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            WelcomePractice.IsEnabled = model.QuickStartPractice != ReminderPracticeState.Open;
        }

        private void WelcomePractice_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is OptionsViewModel model) model.TryPracticeReminder(WelcomeMode.SelectedIndex == 1);
            RefreshWelcomeFeedback();
        }

        private void WelcomeSettings_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is OptionsViewModel model && !model.CompleteQuickStart())
            {
                WelcomeFeedback.Text = model.SaveError;
                WelcomeFeedback.Visibility = Visibility.Visible;
                return;
            }
            quickStartTimer.Stop();
            WelcomePreview.Source = null;
            WelcomeView.Visibility = Visibility.Collapsed;
            Sections.Visibility = Visibility.Visible;
            Sections.SelectedIndex = 0;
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
