using ProjectEye.Core;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;

namespace ProjectEye.ViewModels
{
    public class OptionsViewModel : UINotifyPropertyChanged
    {
        public OptionsModel Model { get; set; }
        public Command applyCommand { get; set; }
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

        public DurationSetting ReminderInterval { get; }
        public DurationSetting RestDuration { get; }
        public DurationSetting PreAlertLead { get; }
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

        private const int BreakReminderSection = 0;
        private const int PomodoroSection = 1;
        private const int AppearanceSection = 2;
        private const int ReminderAppearancePage = 1;
        private bool previewPlaying;
        private int selectedSectionIndex;
        private int selectedAppearanceIndex;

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
            this.systemResources = systemResources;
            this.sound = sound;
            this.theme = theme;
            Model = new OptionsModel();
            Model.Data = config.options;
            Model.Themes = systemResources.Themes;
            Model.Animations = systemResources.Animations;
            Model.PreAlertActions = systemResources.PreAlertActions;
            Model.Languages = systemResources.Languages;
            ReminderPreview = new ReminderPreview(theme, screens, Model);
            previewCommand = new Command(_ =>
            {
                SelectedAppearanceIndex = ReminderAppearancePage;
                SelectedSectionIndex = AppearanceSection;
            });
            var general = Model.Data.General;
            var tomato = Model.Data.Tomato;
            var style = Model.Data.Style;
            ReminderInterval = new DurationSetting(general.WarnTime, 1, 420, value => general.WarnTime = value);
            RestDuration = new DurationSetting(general.RestTime, 1, 300, value => general.RestTime = value);
            PreAlertLead = new DurationSetting(style.PreAlertTime, 3, 60, value => style.PreAlertTime = value);
            WorkDuration = new DurationSetting(tomato.WorkMinutes, 1, 420, value => tomato.WorkMinutes = value);
            ShortBreakDuration = new DurationSetting(tomato.ShortRestMinutes, 1, 420, value => tomato.ShortRestMinutes = value);
            LongBreakDuration = new DurationSetting(tomato.LongRestMinutes, 1, 420, value => tomato.LongRestMinutes = value);
            BreakEndSound = new FileSetting(general.SoundPath, value => general.SoundPath = value);
            WorkStartSound = new FileSetting(tomato.WorkStartSoundPath, value => tomato.WorkStartSoundPath = value);
            WorkEndSound = new FileSetting(tomato.WorkEndSoundPath, value => tomato.WorkEndSoundPath = value);
            PreAlertIcon = new FileSetting(style.PreAlertIcon);
            WorkIllustration = new FileSetting(style.DataWindowWorkTimeImagePath);
            RestIllustration = new FileSetting(style.DataWindowRestTimeImagePath);
            SkipIllustration = new FileSetting(style.DataWindowSkipImagePath);

            string[] version = Assembly.GetExecutingAssembly().GetName().Version.ToString().Split('.');
            Model.Version = version[0] + "." + version[1] + "." + version[2];


            applyCommand = new Command(new Action<object>(applyCommand_action));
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

        /// <summary>
        /// 打开窗口命令
        /// </summary>
        /// <param name="obj"></param>
        private void openWindowCommand_action(object obj)
        {
            string window = obj.ToString();
            if (window == "TipViewDesignWindow")
            {
                if (!ReminderPreview.CanOpenDesigner) return;
                var designer = WindowManager.CreateWindowInScreen(window, ReminderPreview.SelectedDisplay.Screen, true, true);
                ((TipViewDesignViewModel)designer.DataContext).EditingTheme = ReminderPreview.SelectedTheme.ThemeName;
                designer.Resources.MergedDictionaries.Add(ReminderPreview.GetPalette(ReminderPreview.SelectedTheme.ThemeName));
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
            Model.Data.Behavior.BreakProgressList.Remove(Model.SelectedItem);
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
                Modal("进程已存在，请勿重复添加");
            }
            else
            {
                Model.Data.Behavior.BreakProgressList.Add(process);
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

        private async Task PlaySoundAsync(FileSetting setting)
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

        private void applyCommand_action(object obj)
        {
            if (ReminderInterval.HasError || RestDuration.HasError || (Model.IsPreAlert && PreAlertLead.HasError))
            {
                SelectedSectionIndex = BreakReminderSection;
                Modal((string)Application.Current.Resources["Lang_SettingsFixDuration"]);
                return;
            }
            if (WorkDuration.HasError || ShortBreakDuration.HasError || LongBreakDuration.HasError)
            {
                SelectedSectionIndex = PomodoroSection;
                Modal((string)Application.Current.Resources["Lang_SettingsFixDuration"]);
                return;
            }

            var style = Model.Data.Style;
            string previousWorkImage = style.DataWindowWorkTimeImagePath;
            string previousRestImage = style.DataWindowRestTimeImagePath;
            string previousSkipImage = style.DataWindowSkipImagePath;
            string previousPreAlertIcon = style.PreAlertIcon;
            style.DataWindowWorkTimeImagePath = WorkIllustration.Path;
            style.DataWindowRestTimeImagePath = RestIllustration.Path;
            style.DataWindowSkipImagePath = SkipIllustration.Path;
            style.PreAlertIcon = PreAlertIcon.Path;

            string msg = (string)Application.Current.Resources["Lang_SettingsSaveFailed"];
            theme.HandleDarkMode();
            if (config.Save())
            {
                msg = $"{Application.Current.Resources["Lang_Optionupdated"]}";
                //处理开机启动
                if (!ShortcutHelper.SetStartup(config.options.General.Startup))
                {
                    msg = $"{Application.Current.Resources["Lang_Optionupdated"]}";
                }
                //处理休息间隔调整
                if (mainService.SetWarnTime(config.options.General.WarnTime))
                {
                    msg = $"{Application.Current.Resources["Lang_Optionupdated"]}";
                }
                //处理主题切换
                theme.SetTheme(config.options.Style.Theme.ThemeName);
                try
                {
                    if (ReminderPreview.SaveChanges()) mainService.CreateTipWindows();
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is InvalidOperationException || error is Newtonsoft.Json.JsonException)
                {
                    LogHelper.Warning(error.ToString());
                    mainService.CreateTipWindows();
                    msg = (string)Application.Current.Resources["Lang_SettingsTextSaveFailed"];
                }

                if ((previousWorkImage ?? "") != WorkIllustration.Path ||
                    (previousRestImage ?? "") != RestIllustration.Path ||
                    (previousSkipImage ?? "") != SkipIllustration.Path)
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
                Model.RefreshChoices(systemResources);
                ReminderPreview.RefreshThemes();
                RefreshPreview();
            }
            else
            {
                style.DataWindowWorkTimeImagePath = previousWorkImage;
                style.DataWindowRestTimeImagePath = previousRestImage;
                style.DataWindowSkipImagePath = previousSkipImage;
                style.PreAlertIcon = previousPreAlertIcon;
            }
            Modal(msg);
        }

        private void Modal(string text)
        {
            Model.ModalText = text;
            Model.ShowModal = true;
        }
    }
}
