using ProjectEye.Core.Models.Options;
using Project1.UI.Cores;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Resources;
using System.Windows.Threading;
using Icon = System.Drawing.Icon;

namespace ProjectEye.Core.Service
{
    /// <summary>
    /// 管理和显示托盘图标
    /// </summary>
    public class TrayService : IService
    {
        //托盘图标
        private System.Windows.Forms.NotifyIcon notifyIcon;

        //Service
        private readonly App app;
        private readonly MainService mainService;
        private readonly ConfigService config;
        private readonly BackgroundWorkerService backgroundWorker;
        private readonly ThemeService theme;
        private readonly SettingsWindowHost settingsWindow = new SettingsWindowHost();
        //托盘菜单项
        private ContextMenu contextMenu;
        private readonly ResourceDictionary trayMenuStyles = new ResourceDictionary
        {
            Source = new Uri("/ProjectEye;component/Resources/TrayMenu.xaml", UriKind.Relative)
        };
        private MenuItem currentReminderStatus;
        private MenuItem lastReminderStatus;
        private readonly DispatcherTimer reminderStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private MenuItem menuItem_NoReset;
        private MenuItem menuItem_Statistic;
        private MenuItem menuItem_Options;
        private MenuItem menuItem_Quit;

        private MenuItem menuItem_NoReset_OneHour;
        private MenuItem menuItem_NoReset_TwoHour;
        private MenuItem menuItem_NoReset_Forver;
        private MenuItem menuItem_NoReset_Off;

        private readonly DispatcherTimer noresetTimer = new DispatcherTimer();
        private DateTime? reminderPauseUntil;
        private Action balloonClick;

        private string lastIcon = string.Empty;

        //event
        /// <summary>
        /// 鼠标单击托盘图标时发生
        /// </summary>
        public event System.Windows.Forms.MouseEventHandler MouseClickTrayIcon;
        /// <summary>
        /// 鼠标停留在托盘图标上时发生
        /// </summary>
        public event System.Windows.Forms.MouseEventHandler MouseMoveTrayIcon;
        public TrayService(
            App app,
            MainService mainService,
            ConfigService config,
            BackgroundWorkerService backgroundWorker,
            ThemeService theme)
        {
            this.app = app;
            this.mainService = mainService;
            this.config = config;
            this.backgroundWorker = backgroundWorker;
            this.theme = theme;
            this.config.Changed += new EventHandler(config_Changed);
            this.theme.OnChangedTheme += Theme_OnChangedTheme;
            app.Deactivated += (sender, args) =>
            {
                if (contextMenu != null) contextMenu.IsOpen = false;
            };
            app.Exit += new ExitEventHandler(app_Exit);
            app.Exit += (sender, args) => settingsWindow.Dispose();
            mainService.OnLeaveEvent += MainService_OnLeaveEvent;
            mainService.OnStart += MainService_OnStart;
            mainService.OnLoadedLanguage += MainService_OnLoadedLanguage;
            backgroundWorker.DoWork += BackgroundWorker_DoWork;
            backgroundWorker.OnCompleted += BackgroundWorker_OnCompleted;

            notifyIcon = new System.Windows.Forms.NotifyIcon();
            reminderStatusTimer.Tick += (sender, args) => RefreshReminderStatus();
            noresetTimer.Tick += (sender, args) => SetNoReset(-1);
        }

        private void MainService_OnLoadedLanguage(object service, int msg)
        {
            CreateTrayMenu();
        }

        //主题更改时
        private void Theme_OnChangedTheme(string OldThemeName, string NewThemeName)
        {
            if (contextMenu != null) ApplyTrayPalette();
        }

        private void MainService_OnStart(object service, int msg)
        {
            if (!backgroundWorker.IsBusy)
            {
                if (config.options.General.IsTomatoMode)
                {
                    UpdateIcon("tomato");
                }
                else if (config.options.General.Noreset)
                {
                    UpdateIcon("dizzy");
                }
                else
                {
                    UpdateIcon("sunglasses");
                }
            }
            if (contextMenu != null && !config.options.General.Noreset)
            {
                menuItem_NoReset_OneHour.IsChecked = false;
                menuItem_NoReset_TwoHour.IsChecked = false;
                menuItem_NoReset_Forver.IsChecked = false;
                menuItem_NoReset.IsChecked = false;
                menuItem_NoReset_Off.IsChecked = true;
            }
        }

        private void MainService_OnLeaveEvent(object service, int msg)
        {
            UpdateIcon("sleeping");
        }

        #region Init
        public void Init()
        {
            //托盘菜单
            CreateTrayMenu();


            //notifyIcon.Text = "Project Eye";
            notifyIcon.Visible = true;
            notifyIcon.MouseMove += NotifyIcon_MouseMove;
            notifyIcon.MouseClick += notifyIcon_MouseClick;
            notifyIcon.MouseDoubleClick += NotifyIcon_MouseDoubleClick;
            notifyIcon.BalloonTipClicked += (sender, args) =>
            {
                var action = balloonClick;
                balloonClick = null;
                action?.Invoke();
            };
            if (config.IsFirstRun)
            {
                app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    BalloonTipIcon("Project Eye", (string)app.FindResource("Lang_QuickStartWelcome"));
                    balloonClick = () => menuItem_Options_Click(null, EventArgs.Empty);
                }));
            }
        }
        #endregion

        #region Events
        private void NotifyIcon_MouseMove(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (!backgroundWorker.IsBusy)
            {
                SetText("Project Eye\r\n" + FormatReminderState(DateTime.Now, includeTime: false));
            }
            MouseMoveTrayIcon?.Invoke(sender, e);
        }

        private static string TrayText(string key) => (string)Application.Current.Resources["Lang_Tray" + key];

        internal string GetCurrentReminderText() =>
            string.Format(TrayText("Current"), FormatReminderState(DateTime.Now, includeTime: true));

        private string FormatReminderState(DateTime now, bool includeTime)
        {
            var state = mainService.GetReminderState(now);
            string label = TrayText("State_" + state);
            if (state == ReminderState.Counting)
            {
                var remaining = TimeSpan.FromMinutes(mainService.GetRestCountdownMinutes());
                var deadline = now.Add(remaining);
                if (!mainService.IsDeadlineInActiveWorkWindow(deadline))
                    return string.Format(TrayText("NoReminderBeforeEnd"), label);
                int seconds = (int)Math.Ceiling(remaining.TotalSeconds);
                var resources = Application.Current.Resources;
                string duration = seconds < 60 ? $"{seconds} {resources["Lang_Seconds_n"]}" :
                    $"{seconds / 60} {resources["Lang_Minutes_n"]}";
                label = string.Format(TrayText("Countdown"), label, duration);
                if (includeTime) label += " · " + deadline.ToString(deadline.Date == now.Date ? "t" : "g");
            }
            else if (includeTime && state == ReminderState.OutsideHours)
            {
                var nextStart = mainService.GetNextWorkScheduleStart(now);
                if (nextStart.HasValue) label = string.Format(TrayText("NextWorkHours"), label, nextStart.Value.ToString("g"));
            }
            else if (includeTime && state == ReminderState.Paused && reminderPauseUntil.HasValue)
            {
                label = string.Format(TrayText("ResumeAt"), label, reminderPauseUntil.Value.ToString("g"));
            }
            return label;
        }

        private string FormatLastReminder()
        {
            var outcome = mainService.LastReminderOutcome;
            string label = TrayText("Outcome_" + outcome);
            return outcome == ReminderOutcome.None ? label : label + " · " + mainService.LastReminderDecisionAt.ToString("G");
        }

        private void RefreshReminderStatus()
        {
            currentReminderStatus.Header = GetCurrentReminderText();
            lastReminderStatus.Header = string.Format(TrayText("Last"), FormatLastReminder());
        }

        private string BuildReminderDiagnostic()
        {
            var now = DateTime.Now;
            var assembly = typeof(TrayService).Assembly;
            var version = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                assembly, typeof(AssemblyInformationalVersionAttribute));
            string current = string.Format(TrayText("Current"), FormatReminderState(now, includeTime: true));
            string last = string.Format(TrayText("Last"), FormatLastReminder());
            return $"Project Eye {version?.InformationalVersion ?? assembly.GetName().Version.ToString()} · {now:yyyy-MM-dd HH:mm:ss zzz}" +
                Environment.NewLine + current + Environment.NewLine + last;
        }

        private void CopyReminderDiagnostic(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(BuildReminderDiagnostic());
            }
            catch (ExternalException)
            {
                BalloonTipIcon("Project Eye", TrayText("CopyFailed"));
            }
        }

        //有后台工作任务在运行时
        private void BackgroundWorker_DoWork()
        {
            UpdateIcon("overheated", false);
            SetText($"Project Eye: {Application.Current.Resources["Lang_TimeconsumingOperation"]}");
        }
        //后台工作任务运行结束时
        private void BackgroundWorker_OnCompleted()
        {
            SetText("Project Eye");
            UpdateIcon();
        }

        private void MenuItem_NoReset_Off_Click(object sender, RoutedEventArgs e)
        {
            OnNoResetAction(sender, -1);
        }

        private void MenuItem_NoReset_Forver_Click(object sender, RoutedEventArgs e)
        {
            OnNoResetAction(sender, 0);
        }

        private void MenuItem_NoReset_TwoHour_Click(object sender, RoutedEventArgs e)
        {
            OnNoResetAction(sender, 2);
        }

        private void MenuItem_NoReset_OneHour_Click(object sender, RoutedEventArgs e)
        {
            OnNoResetAction(sender, 1);
        }
        private void menuItem_Statistic_Click(object sender, EventArgs e)
        {
            WindowManager.CreateWindowInScreen("StatisticWindow");
            WindowManager.Show("StatisticWindow");
        }

        private void config_Changed(object sender, EventArgs e)
        {
            menuItem_NoReset.IsChecked = config.options.General.Noreset;
            menuItem_Statistic.Visibility = config.options.General.Data ? Visibility.Visible : Visibility.Collapsed;


            var oldOptions = sender as OptionsModel;
            if (oldOptions.General.IsTomatoMode != config.options.General.IsTomatoMode)
            {

                UpdateIcon(config.options.General.IsTomatoMode ?
                "tomato" :
               config.options.General.Noreset ?
               "dizzy"
               : "sunglasses");
                if (config.options.General.IsTomatoMode)
                {
                    menuItem_NoReset.Visibility = Visibility.Collapsed;
                }
                else
                {
                    menuItem_NoReset.Visibility = Visibility.Visible;
                }
            }
        }

        private void menuItem_Options_Click(object sender, EventArgs e)
        {
            var options = WindowManager.GetWindows("OptionsWindow")?.FirstOrDefault();
            if (options == null && settingsWindow.Show(ShowClassicSettings)) return;
            ShowClassicSettings();
        }

        private void ShowClassicSettings()
        {
            var options = WindowManager.GetWindows("OptionsWindow")?.FirstOrDefault()
                ?? WindowManager.CreateWindowInScreen("OptionsWindow");
            if (options.WindowState == WindowState.Minimized) options.WindowState = WindowState.Normal;
            options.Show();
            options.Activate();
        }



        private void notifyIcon_MouseClick(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            theme.HandleDarkMode();
            MouseClickTrayIcon?.Invoke(sender, e);
            if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                if (backgroundWorker.IsBusy)
                {
                    return;
                }
                //右键单击弹出托盘菜单
                contextMenu.IsOpen = true;
                //激活主窗口，用于处理关闭托盘菜单
                App.Current.MainWindow.Activate();

            }
        }

        private void menuItem_Exit_Click(object sender, EventArgs e)
        {
            Application.Current.Shutdown();
        }

        private void app_Exit(object sender, ExitEventArgs e)
        {
            reminderStatusTimer.Stop();
            Remove();
        }

        private void NotifyIcon_MouseDoubleClick(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left && !backgroundWorker.IsBusy)
            {
                //双击托盘图标进入或退出番茄时钟模式
                config.SaveOldOptions();
                config.options.General.IsTomatoMode = !config.options.General.IsTomatoMode;
                config.OnChanged();

            }
        }
        #endregion

        #region Function
        private void CreateTrayMenu()
        {
            if (contextMenu != null) contextMenu.IsOpen = false;
            contextMenu = new ContextMenu { Style = (Style)trayMenuStyles["TrayMenu"] };
            contextMenu.SetResourceReference(FrameworkElement.LanguageProperty, UIDefaultSetting.LanguageResourceKey);
            ApplyTrayPalette();
            contextMenu.Opened += (sender, args) =>
            {
                ApplyTrayPalette();
                RefreshReminderStatus();
                reminderStatusTimer.Start();
            };
            contextMenu.Closed += (sender, args) => reminderStatusTimer.Stop();
            currentReminderStatus = new MenuItem
            {
                Style = (Style)trayMenuStyles["TrayStatusItem"], IsEnabled = false
            };
            lastReminderStatus = new MenuItem
            {
                Style = (Style)trayMenuStyles["TrayPreviousStatusItem"], IsEnabled = false
            };
            var diagnosticItem = CreateTrayItem("Lang_TrayCopyDiagnostic", CopyReminderDiagnostic, "\uE8C8");
            menuItem_Statistic = CreateTrayItem("Lang_Statistics", menuItem_Statistic_Click, "\uE9D9");
            menuItem_Statistic.Visibility = config.options.General.Data ? Visibility.Visible : Visibility.Collapsed;
            menuItem_Options = CreateTrayItem("Lang_Settings", menuItem_Options_Click, "\uE713");
            menuItem_NoReset = CreateTrayItem("Lang_Suspendnow", null, "\uE823");
            menuItem_NoReset.Visibility = config.options.General.IsTomatoMode ? Visibility.Collapsed : Visibility.Visible;
            menuItem_NoReset_OneHour = CreateTrayItem("Lang_Onehours", MenuItem_NoReset_OneHour_Click);
            menuItem_NoReset_TwoHour = CreateTrayItem("Lang_Twohours", MenuItem_NoReset_TwoHour_Click);
            menuItem_NoReset_Forver = CreateTrayItem("Lang_Suspenduntilnextstartup", MenuItem_NoReset_Forver_Click);
            menuItem_NoReset_Off = CreateTrayItem("Lang_Disabled", MenuItem_NoReset_Off_Click);

            bool paused = config.options.General.Noreset;
            int hours = noresetTimer.IsEnabled ? (int)noresetTimer.Interval.TotalHours : 0;
            menuItem_NoReset.IsChecked = paused;
            menuItem_NoReset_OneHour.IsChecked = paused && hours == 1;
            menuItem_NoReset_TwoHour.IsChecked = paused && hours == 2;
            menuItem_NoReset_Forver.IsChecked = paused && hours == 0;
            menuItem_NoReset_Off.IsChecked = !paused;
            menuItem_NoReset.Items.Add(menuItem_NoReset_OneHour);
            menuItem_NoReset.Items.Add(menuItem_NoReset_TwoHour);
            menuItem_NoReset.Items.Add(menuItem_NoReset_Forver);
            menuItem_NoReset.Items.Add(menuItem_NoReset_Off);

            menuItem_Quit = CreateTrayItem("Lang_Quit", menuItem_Exit_Click, "\uE8BB");
            contextMenu.Items.Add(currentReminderStatus);
            contextMenu.Items.Add(lastReminderStatus);
            contextMenu.Items.Add(diagnosticItem);
            contextMenu.Items.Add(new Separator { Style = (Style)trayMenuStyles["TrayMenuDivider"] });
            contextMenu.Items.Add(menuItem_Statistic);
            contextMenu.Items.Add(menuItem_Options);
            contextMenu.Items.Add(menuItem_NoReset);
            contextMenu.Items.Add(new Separator { Style = (Style)trayMenuStyles["TrayMenuDivider"] });
            contextMenu.Items.Add(menuItem_Quit);
        }

        private MenuItem CreateTrayItem(string label, RoutedEventHandler click, string icon = null)
        {
            var item = new MenuItem
            {
                Header = app.FindResource(label),
                Style = (Style)trayMenuStyles["TrayMenuItem"]
            };
            if (click != null) item.Click += click;
            if (icon != null) item.Icon = new TextBlock { Text = icon, Style = (Style)trayMenuStyles["TrayMenuIcon"] };
            return item;
        }

        private void ApplyTrayPalette()
        {
            var palette = contextMenu.Resources;
            string variant = UIDefaultSetting.DefaultThemeName == "Dark" ? "TrayDark" : "TrayLight";
            bool highContrast = SystemParameters.HighContrast;
            palette["TrayBackground"] = highContrast ? SystemColors.WindowBrush : trayMenuStyles[variant + "Background"];
            palette["TrayBorder"] = highContrast ? SystemColors.WindowTextBrush : trayMenuStyles[variant + "Border"];
            palette["TrayText"] = highContrast ? SystemColors.WindowTextBrush : trayMenuStyles[variant + "Text"];
            palette["TraySecondary"] = highContrast ? SystemColors.WindowTextBrush : trayMenuStyles[variant + "Secondary"];
            palette["TraySelection"] = highContrast ? SystemColors.HighlightBrush : trayMenuStyles[variant + "Selection"];
            palette["TraySelectionText"] = highContrast ? SystemColors.HighlightTextBrush : palette["TrayText"];
        }

        public void Remove()
        {
            notifyIcon.Visible = false;
        }
        public void UpdateIcon(string name = "", bool save = true)
        {
            name = name == "" ? lastIcon : name;
            if (name == "")
            {
                name = "sunglasses";
            }
            if (notifyIcon != null && name != "")
            {
                Uri iconUri = new Uri("/ProjectEye;component/Resources/" + name + ".ico", UriKind.RelativeOrAbsolute);
                StreamResourceInfo info = Application.GetResourceStream(iconUri);
                notifyIcon.Icon = new Icon(info.Stream);
                if (save)
                {
                    lastIcon = name;
                }
            }
        }
        /// <summary>
        /// 设置不提醒操作
        /// </summary>
        /// <param name="hour">-1时关闭；0打开；大于0则在到达设定的值（小时）后重新启动</param>
        private void SetNoReset(int hour)
        {
            config.options.General.Noreset = true;
            menuItem_NoReset_OneHour.IsChecked = false;
            menuItem_NoReset_TwoHour.IsChecked = false;
            menuItem_NoReset_Forver.IsChecked = false;
            menuItem_NoReset_Off.IsChecked = false;
            menuItem_NoReset.IsChecked = true;
            noresetTimer.Stop();
            reminderPauseUntil = null;
            UpdateIcon("dizzy");
            if (hour == -1)
            {
                //关闭
                config.options.General.Noreset = false;
                menuItem_NoReset.IsChecked = false;
                menuItem_NoReset_Off.IsChecked = true;
                mainService.Start();
                UpdateIcon("sunglasses");

            }
            else if (hour == 0)
            {
                //直到下次启动
                menuItem_NoReset.IsChecked = true;
                mainService.Pause(false);
            }
            else
            {
                //指定计时
                menuItem_NoReset.IsChecked = true;
                mainService.Pause(false);

                noresetTimer.Interval = new TimeSpan(hour, 0, 0);
                reminderPauseUntil = DateTime.Now.Add(noresetTimer.Interval);
                noresetTimer.Start();
            }
        }
        private void OnNoResetAction(object sender, int hour)
        {
            var item = sender as MenuItem;
            if (!item.IsChecked)
            {
                SetNoReset(hour);
                item.IsChecked = true;
            }
        }

        /// <summary>
        /// 设置托盘图标文本
        /// </summary>
        /// <param name="text"></param>
        public void SetText(string text)
        {
            notifyIcon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }

        /// <summary>
        /// 显示气泡或通知（在windows7上是任务栏气泡，win10上是系统通知）
        /// </summary>
        public void BalloonTipIcon(string title, string content, System.Windows.Forms.ToolTipIcon icon = System.Windows.Forms.ToolTipIcon.None)
        {
            balloonClick = null;
            notifyIcon.BalloonTipTitle = title;
            notifyIcon.BalloonTipText = content;
            notifyIcon.BalloonTipIcon = icon;
            notifyIcon.ShowBalloonTip(5000);
        }
        #endregion
    }
}
