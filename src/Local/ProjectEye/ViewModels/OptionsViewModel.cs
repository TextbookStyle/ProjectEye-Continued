using ProjectEye.Core;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using ProjectEye.Views;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ProjectEye.ViewModels
{
    public class OptionsViewModel : UINotifyPropertyChanged
    {
        public OptionsModel Model { get; set; }
        public Command retrySaveCommand { get; }
        public Command openurlCommand { get; set; }
        public Command inkCommand { get; set; }
        public Command playSoundCommand { get; }
        public Command restoreDefaultFileCommand { get; }
        public Command updateCommand { get; set; }
        public Command showWindowCommand { get; set; }
        public Command addBreackProcessCommand { get; set; }
        public Command removeBreackProcessCommand { get; set; }
        public Command openWindowCommand { get; set; }
        public Command previewCommand { get; }
        public ReminderPreview ReminderPreview { get; }
        internal int LayoutRevision { get; private set; }
        internal bool IsLayoutEditorOpen => WindowManager.GetWindows("TipViewDesignWindow") != null;

        public WorkScheduleSetting WorkSchedule { get; }
        public DurationSetting ReminderInterval { get; }
        public DurationSetting RestDuration { get; }
        public DurationSetting ReminderWait { get; }
        public DurationSetting PreAlertLead { get; }
        public DurationSetting DarkStart { get; }
        public DurationSetting DarkEnd { get; }
        public DurationSetting WorkDuration { get; }
        public DurationSetting ShortBreakDuration { get; }
        public DurationSetting LongBreakDuration { get; }
        public FileSetting BreakEndSound { get; }
        public FileSetting WorkStartSound { get; }
        public FileSetting WorkEndSound { get; }
        public FileSetting PreAlertIcon { get; }
        public FileSetting WorkIllustration { get; }
        public FileSetting RestIllustration { get; }
        public FileSetting SkipIllustration { get; }

        private const int AppearanceSection = 2;
        private const int ReminderAppearancePage = 1;
        private readonly DispatcherTimer saveTimer;
        private bool settingsDirty;
        private bool saving;
        private string saveError;
        private bool previewPlaying;
        private int selectedSectionIndex;
        private int selectedAppearanceIndex;

        public string SaveError
        {
            get { return saveError; }
            private set
            {
                if (saveError == value) return;
                saveError = value;
                OnPropertyChanged(nameof(SaveError));
                OnPropertyChanged(nameof(HasSaveError));
            }
        }

        public bool HasSaveError => SaveError != null;

        public int SelectedSectionIndex
        {
            get { return selectedSectionIndex; }
            set
            {
                if (selectedSectionIndex == value) return;
                selectedSectionIndex = value;
                OnPropertyChanged(nameof(SelectedSectionIndex));
                RefreshPreview();
            }
        }

        public int SelectedAppearanceIndex
        {
            get { return selectedAppearanceIndex; }
            set
            {
                if (value < 0 || selectedAppearanceIndex == value) return;
                selectedAppearanceIndex = value;
                OnPropertyChanged(nameof(SelectedAppearanceIndex));
                RefreshPreview();
            }
        }

        internal void RefreshPreview()
        {
            if (SelectedSectionIndex == AppearanceSection && SelectedAppearanceIndex == ReminderAppearancePage)
            {
                ReminderPreview.Refresh();
            }
        }

        internal void ShowImageSelectionError()
        {
            Modal((string)Application.Current.Resources["Lang_SettingsImageUnreadable"]);
        }

        private readonly ConfigService config;
        private readonly MainService mainService;
        private readonly ScreenService screens;
        private readonly SystemResourcesService systemResources;
        private readonly SoundService sound;
        private readonly ThemeService theme;
        public OptionsViewModel(ConfigService config,
            MainService mainService,
            SystemResourcesService systemResources,
            SoundService sound,
            ThemeService theme,
            ScreenService screens)
        {
            this.config = config;
            this.mainService = mainService;
            this.screens = screens;
            this.systemResources = systemResources;
            this.sound = sound;
            this.theme = theme;
            Model = new OptionsModel();
            Model.Data = config.options;
            Model.Themes = systemResources.Themes;
            Model.Animations = systemResources.Animations;
            Model.PreAlertActions = systemResources.PreAlertActions;
            Model.Languages = systemResources.Languages;
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += (sender, args) => SavePendingChanges();
            ReminderPreview = new ReminderPreview(theme, screens, Model);
            ReminderPreview.TextEdited += RestartSaveTimer;
            previewCommand = new Command(_ =>
            {
                SelectedAppearanceIndex = ReminderAppearancePage;
                SelectedSectionIndex = AppearanceSection;
            });
            var general = Model.Data.General;
            var tomato = Model.Data.Tomato;
            var behavior = Model.Data.Behavior;
            var style = Model.Data.Style;
            WorkSchedule = new WorkScheduleSetting(behavior.WorkSchedule, QueueSettingsChange);
            ReminderInterval = new DurationSetting(general.WarnTime, 1, 420, value => general.WarnTime = value,
                QueueSettingsChange, presets: new[] { 20, 30, 60 });
            RestDuration = new DurationSetting(general.RestTime, 1, 300, value => general.RestTime = value, QueueSettingsChange, usesSeconds: true);
            ReminderWait = new DurationSetting(behavior.ReminderWaitSeconds, 0, Core.Models.Options.BehaviorModel.MaximumReminderWaitSeconds,
                value => behavior.ReminderWaitSeconds = value, QueueSettingsChange, usesSeconds: true, allowsUnlimited: true);
            PreAlertLead = new DurationSetting(style.PreAlertTime, 3, 60, value => style.PreAlertTime = value, QueueSettingsChange, usesSeconds: true);
            DarkStart = new DurationSetting(style.AutoDarkStartH * 60 + style.AutoDarkStartM, 0, 1439, value =>
            {
                style.AutoDarkStartH = value / 60;
                style.AutoDarkStartM = value % 60;
            }, QueueSettingsChange);
            DarkEnd = new DurationSetting(style.AutoDarkEndH * 60 + style.AutoDarkEndM, 0, 1439, value =>
            {
                style.AutoDarkEndH = value / 60;
                style.AutoDarkEndM = value % 60;
            }, QueueSettingsChange);
            WorkDuration = new DurationSetting(tomato.WorkMinutes, 1, 420, value => tomato.WorkMinutes = value,
                QueueSettingsChange, presets: new[] { 25, 45, 60 });
            ShortBreakDuration = new DurationSetting(tomato.ShortRestMinutes, 1, 420, value => tomato.ShortRestMinutes = value,
                QueueSettingsChange, presets: new[] { 5, 10, 15 });
            LongBreakDuration = new DurationSetting(tomato.LongRestMinutes, 1, 420, value => tomato.LongRestMinutes = value,
                QueueSettingsChange, presets: new[] { 15, 20, 30 });
            BreakEndSound = new FileSetting(general.SoundPath, value => { general.SoundPath = value; QueueSettingsChange(); });
            WorkStartSound = new FileSetting(tomato.WorkStartSoundPath, value => { tomato.WorkStartSoundPath = value; QueueSettingsChange(); });
            WorkEndSound = new FileSetting(tomato.WorkEndSoundPath, value => { tomato.WorkEndSoundPath = value; QueueSettingsChange(); });
            PreAlertIcon = new FileSetting(style.PreAlertIcon, value => { style.PreAlertIcon = value; QueueSettingsChange(); });
            WorkIllustration = new FileSetting(style.DataWindowWorkTimeImagePath, value => { style.DataWindowWorkTimeImagePath = value; QueueSettingsChange(); });
            RestIllustration = new FileSetting(style.DataWindowRestTimeImagePath, value => { style.DataWindowRestTimeImagePath = value; QueueSettingsChange(); });
            SkipIllustration = new FileSetting(style.DataWindowSkipImagePath, value => { style.DataWindowSkipImagePath = value; QueueSettingsChange(); });

            var assembly = Assembly.GetExecutingAssembly();
            Model.Version = ((AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                assembly, typeof(AssemblyInformationalVersionAttribute)))?.InformationalVersion
                ?? assembly.GetName().Version.ToString(3);


            retrySaveCommand = new Command(_ => SavePendingChanges());
            openurlCommand = new Command(new Action<object>(openurlCommand_action));
            inkCommand = new Command(new Action<object>(inkCommand_action));
            playSoundCommand = new Command(async item => await PlaySoundAsync((FileSetting)item));
            restoreDefaultFileCommand = new Command(item => ((FileSetting)item).Path = string.Empty);
            updateCommand = new Command(new Action<object>(updateCommand_action));
            showWindowCommand = new Command(new Action<object>(showWindowCommand_action));
            addBreackProcessCommand = new Command(new Action<object>(addBreackProcessCommand_action));
            removeBreackProcessCommand = new Command(new Action<object>(removeBreackProcessCommand_action));
            openWindowCommand = new Command(new Action<object>(openWindowCommand_action));
        }

        internal bool ShouldShowWelcome => !config.PreviousOptions.General.QuickStartCompleted;
        internal ReminderPracticeState QuickStartPractice => mainService.PracticeState;
        internal string QuickStartFeedback => QuickStartPractice == ReminderPracticeState.Ready
            ? null : (string)Application.Current.Resources["Lang_QuickStart" + QuickStartPractice];
        internal bool TryPracticeReminder() => mainService.TryShowPracticeReminder();

        internal BitmapSource CreateWelcomePreview(bool compact)
        {
            if (compact) return ReminderPreview.Capture(CompactTipWindow.CreatePreview());
            using (var sample = new ReminderPreview(theme, screens, Model))
            {
                sample.Refresh();
                return ReminderPreview.Capture(sample.Content, focusReminder: true);
            }
        }

        internal bool CompleteQuickStart()
        {
            if (ShouldShowWelcome)
            {
                Model.Data.General.QuickStartCompleted = true;
                QueueSettingsChange();
            }
            if (!SavePendingChanges()) return false;
            mainService.ResetPracticeReminder();
            return true;
        }

        /// <summary>
        /// 打开窗口命令
        /// </summary>
        /// <param name="obj"></param>
        private void openWindowCommand_action(object obj)
        {
            string window = obj.ToString();
            if (window == "TipViewDesignWindow")
            {
                var existing = WindowManager.GetWindows(window)?.FirstOrDefault();
                if (existing != null)
                {
                    existing.Activate();
                    return;
                }
                if (!ReminderPreview.CanOpenDesigner || !SavePendingChanges()) return;
                var display = ReminderPreview.SelectedDisplay;
                var theme = ReminderPreview.SelectedTheme;
                var designer = WindowManager.CreateWindowInScreen(window, display.Screen, true, true);
                designer.Resources.MergedDictionaries.Add(ReminderPreview.GetPalette(theme.ThemeName));
                var editor = (TipViewDesignViewModel)designer.DataContext;
                editor.Edit(theme.ThemeName, theme.DisplayName, display.Label);
                editor.LayoutSaved += () =>
                {
                    ReminderPreview.Refresh();
                    LayoutRevision++;
                };
            }
            else
            {
                WindowManager.CreateWindowInScreen(window);
            }
            WindowManager.Show(window);
        }

        /// <summary>
        /// 移除进程命令
        /// </summary>
        /// <param name="obj"></param>
        private void removeBreackProcessCommand_action(object obj)
        {
            if (Model.Data.Behavior.BreakProgressList.Remove(Model.SelectedItem)) QueueSettingsChange();
        }

        /// <summary>
        /// 添加跳过进程命令
        /// </summary>
        /// <param name="obj"></param>
        private void addBreackProcessCommand_action(object obj)
        {
            string process = obj.ToString();
            if (process == string.Empty)
            {
                Modal($"{Application.Current.Resources["Lang_Pleaseentertheprocessname"]}");
            }
            else if (Model.Data.Behavior.BreakProgressList.Contains(process))
            {
                Modal((string)Application.Current.Resources["Lang_SettingsProcessExists"]);
            }
            else
            {
                Model.Data.Behavior.BreakProgressList.Add(process);
                QueueSettingsChange();
            }
        }

        private void showWindowCommand_action(object obj)
        {

            WindowManager.CreateWindowInScreen(obj.ToString());

            WindowManager.Show(obj.ToString());
        }

        private void updateCommand_action(object obj)
        {
            WindowManager.CreateWindowInScreen("UpdateWindow");
            WindowManager.Show("UpdateWindow");

            //            string savePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            //                "Update",
            //                "Download",
            //                "ProjectEye.zip");
            //            string outPath = AppDomain.CurrentDomain.BaseDirectory;
            //#if DEBUG
            //            Model.Version = "1.0.3";
            //#endif


        }

        internal async Task PlaySoundAsync(FileSetting setting)
        {
            if (previewPlaying) return;
            previewPlaying = true;
            try
            {
                if (!await sound.PreviewAsync(setting.Path))
                {
                    Modal((string)Application.Current.Resources["Lang_SettingsSoundPlaybackFailed"]);
                }
            }
            finally
            {
                previewPlaying = false;
            }
        }

        private void inkCommand_action(object obj)
        {

            string msg = $"{Application.Current.Resources["Lang_Failed"]}";
            if (ShortcutHelper.CreateDesktopShortcut())
            {
                msg = $"{Application.Current.Resources["Lang_Success"]}";
            }
            Modal(msg);
        }

        private void openurlCommand_action(object obj)
        {
            Process.Start(new ProcessStartInfo(obj.ToString()));
        }

        internal void QueueSettingsChange()
        {
            if (saving) return;
            settingsDirty = true;
            RestartSaveTimer();
        }

        private void RestartSaveTimer()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        internal bool SavePendingChanges()
        {
            if (saving) return true;
            saveTimer.Stop();
            saving = true;
            try
            {
                if (settingsDirty && !SaveSettings()) return false;
                if (ReminderPreview.HasPendingChanges)
                {
                    try
                    {
                        if (ReminderPreview.SaveChanges()) mainService.CreateTipWindows();
                    }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                        error is InvalidOperationException || error is Newtonsoft.Json.JsonException)
                    {
                        LogHelper.Warning(error.ToString());
                        mainService.CreateTipWindows();
                        SaveError = (string)Application.Current.Resources["Lang_SettingsTextSaveFailed"];
                        return false;
                    }
                }
                SaveError = null;
                return true;
            }
            finally
            {
                saving = false;
            }
        }

        private bool SaveSettings()
        {
            var previous = config.PreviousOptions;
            var current = config.options;
            ReminderInterval.Commit();
            RestDuration.Commit();
            ReminderWait.Commit();
            PreAlertLead.Commit();
            DarkStart.Commit();
            DarkEnd.Commit();
            WorkDuration.Commit();
            ShortBreakDuration.Commit();
            LongBreakDuration.Commit();

            bool startupChanged = previous.General.Startup != current.General.Startup;
            try
            {
                if (startupChanged && !ShortcutHelper.SetStartup(current.General.Startup))
                {
                    SaveError = (string)Application.Current.Resources["Lang_SettingsStartupSaveFailed"];
                    return false;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogHelper.Warning(error.ToString());
                SaveError = (string)Application.Current.Resources["Lang_SettingsStartupSaveFailed"];
                return false;
            }

            theme.HandleDarkMode();
            var previousSchedule = current.Behavior.WorkSchedule;
            current.Behavior.WorkSchedule = WorkSchedule.GetSchedule(previousSchedule);
            if (!config.Save())
            {
                current.Behavior.WorkSchedule = previousSchedule;
                SaveError = (string)Application.Current.Resources["Lang_SettingsSaveFailed"];
                return false;
            }
            settingsDirty = false;

            if (!previous.General.QuickStartCompleted && current.General.QuickStartCompleted)
                mainService.ResetPracticeReminder();
            if (previous.General.WarnTime != current.General.WarnTime) mainService.SetWarnTime(current.General.WarnTime);
            theme.SetTheme(current.Style.Theme.ThemeName);
            if (previous.Style.DataWindowWorkTimeImagePath != current.Style.DataWindowWorkTimeImagePath ||
                previous.Style.DataWindowRestTimeImagePath != current.Style.DataWindowRestTimeImagePath ||
                previous.Style.DataWindowSkipImagePath != current.Style.DataWindowSkipImagePath)
            {
                var statistics = WindowManager.GetWindows("StatisticWindow");
                if (statistics != null)
                {
                    foreach (var window in statistics)
                    {
                        (window.DataContext as StatisticViewModel)?.LoadImages();
                    }
                }
            }

            if (previous.Style.Language?.Value != current.Style.Language?.Value)
            {
                Model.RefreshChoices(systemResources);
                ReminderPreview.RefreshThemes();
            }
            RefreshPreview();
            return true;
        }

        private void Modal(string text)
        {
            Model.ModalText = text;
            Model.ShowModal = true;
        }
    }
}
