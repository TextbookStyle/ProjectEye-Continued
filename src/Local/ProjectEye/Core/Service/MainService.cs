using Project1.UI.Cores;
using Microsoft.Win32;
using ProjectEye.Core.Models.Options;
using ProjectEye.ViewModels;
using ProjectEye.Views;
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace ProjectEye.Core.Service
{
    internal enum ReminderState
    {
        Stopped, Counting, Paused, Locked, Sleeping, Away, OutsideHours, Pomodoro, Waiting, Resting
    }

    internal enum ReminderOutcome
    {
        None, Shown, Fullscreen, ConfiguredProgram, PreAlertSkip, ManualSkip, TimedOut
    }

    /// <summary>
    /// Main Service
    /// </summary>
    public class MainService : IService
    {
        /// <summary>
        /// 用眼计时器
        /// </summary>
        private DispatcherTimer work_timer;
        private readonly Stopwatch workTimerStopwatch = new Stopwatch();
        private readonly Stopwatch waitingStopwatch = new Stopwatch();
        private readonly Dispatcher dispatcher;
        private TimeSpan workInterval;
        private DispatcherTimer scheduleTimer;
        private WorkSchedule workSchedule;
        private DateTime? activeWorkWindow;
        private bool workTimerRequested;
        private int waitingSeconds;
        private bool reminderActive;
        private bool restInProgress;
        private bool tomatoRestInProgress;
        private Window practiceReminder;
        internal ReminderPracticeState PracticeState { get; private set; }
        private bool sessionLocked;
        private bool systemSleeping;
        private bool resumeLeaveDetection;
        private bool resumeReturnDetection;
        private bool resumeStatistics;

        internal ReminderOutcome LastReminderOutcome { get; private set; }
        internal DateTime LastReminderDecisionAt { get; private set; }
        internal bool IsSystemUnavailable => sessionLocked || systemSleeping;
        internal event Action<bool> SystemAvailabilityChanged;
        internal event Action ShowReminder;
        internal event Action<bool> HideReminder;
        internal event Action<int?> WaitingTimeChanged;
        /// <summary>
        /// 离开检测计时器
        /// </summary>
        private DispatcherTimer leave_timer;
        /// <summary>
        /// 回来检测计时器
        /// </summary>
        private DispatcherTimer back_timer;
        /// <summary>
        /// 繁忙检测，用于检测用户在休息提示界面是否超时不操作
        /// </summary>
        private DispatcherTimer busy_timer;
        /// <summary>
        /// 用眼计时，用于定时统计和保存用户的用眼时长
        /// </summary>
        private DispatcherTimer useeye_timer;
        /// <summary>
        /// 日期更改计时，用于处理日期变化
        /// </summary>
        private DispatcherTimer date_timer;
        /// <summary>
        /// 日期更改计时重置标记
        /// </summary>
        private bool isDateTimerReset;
        /// <summary>
        /// 预提醒操作
        /// </summary>
        private PreAlertAction preAlertAction;
        internal bool HasPreAlertDecision { get; private set; }
        #region Service
        private readonly ScreenService screen;
        private readonly ConfigService config;
        private readonly CacheService cache;
        private readonly StatisticService statistic;
        private readonly ThemeService theme;
        private readonly SystemResourcesService systemResources;
        #endregion

        #region win32
        //[DllImport("user32.dll", CharSet = CharSet.Auto, ExactSpelling = true)]
        //public static extern IntPtr GetForegroundWindow();
        //[DllImport("user32", SetLastError = true)]
        //public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        #endregion

        #region Event
        public delegate void MainEventHandler(object service, int msg);
        /// <summary>
        /// 用户离开时发生
        /// </summary>
        public event MainEventHandler OnLeaveEvent;
        ///// <summary>
        ///// 用户回来时发生
        ///// </summary>
        //public event MainEventHandler OnComeBackEvent;
        /// <summary>
        /// 计时器重启时发生
        /// </summary>
        public event MainEventHandler OnReStartTimer;
        /// <summary>
        /// 计时器停止时发生
        /// </summary>
        public event MainEventHandler OnPause;
        /// <summary>
        /// 计时器启动时发生
        /// </summary>
        public event MainEventHandler OnStart;
        /// <summary>
        /// 加载语言完成时发生
        /// </summary>
        public event MainEventHandler OnLoadedLanguage;
        /// <summary>
        /// 提示休息后超时未处理时发生
        /// </summary>
        public event MainEventHandler OnHandleTimeout;
        #endregion
        public MainService(App app,
            ScreenService screen,
            ConfigService config,
            CacheService cache,
            StatisticService statistic,
            ThemeService theme,
            SystemResourcesService systemResources)
        {
            this.screen = screen;
            this.config = config;
            this.cache = cache;
            this.statistic = statistic;
            this.theme = theme;
            this.systemResources = systemResources;

            dispatcher = app.Dispatcher;
            app.Exit += app_Exit;
            screen.DisplaysChanged += Screen_DisplaysChanged;
        }

        #region 初始化
        public void Init()
        {
            //关闭暂不提醒
            config.options.General.Noreset = false;
            //关闭番茄时钟模式
            config.options.General.IsTomatoMode = false;

            //初始化用眼计时器
            work_timer = new DispatcherTimer();
            work_timer.Tick += new EventHandler(timer_Tick);
            workInterval = TimeSpan.FromMinutes(config.options.General.WarnTime);
            workSchedule = config.options.Behavior.WorkSchedule;
            scheduleTimer = new DispatcherTimer();
            scheduleTimer.Tick += (sender, args) => UpdateWorkScheduleClock();
            //初始化离开检测计时器
            leave_timer = new DispatcherTimer();
            leave_timer.Tick += new EventHandler(leave_timer_Tick);
            leave_timer.Interval = new TimeSpan(0, 5, 0);
            //初始化回来检测计时器
            back_timer = new DispatcherTimer();
            back_timer.Tick += new EventHandler(back_timer_Tick);
            back_timer.Interval = new TimeSpan(0, 1, 0);
            //初始化繁忙计时器
            busy_timer = new DispatcherTimer();
            busy_timer.Tick += new EventHandler(busy_timer_Tick);
            busy_timer.Interval = TimeSpan.FromMilliseconds(100);
            //初始化用眼统计计时器
            useeye_timer = new DispatcherTimer();
            useeye_timer.Tick += new EventHandler(useeye_timer_Tick);
            useeye_timer.Interval = new TimeSpan(0, 10, 0);

            date_timer = new DispatcherTimer();
            date_timer.Tick += new EventHandler(date_timer_Tick);
            /****调试模式代码****/
#if DEBUG
            //30秒提示休息
            workInterval = TimeSpan.FromSeconds(30);
            //20秒表示离开
            leave_timer.Interval = new TimeSpan(0, 0, 20);
            //每10秒检测回来
            back_timer.Interval = new TimeSpan(0, 0, 10);
            useeye_timer.Interval = new TimeSpan(0, 1, 0);
#endif

            CreateTipWindows();

            //记录鼠标坐标
            SaveCursorPos();

            UpdateDateTimer();

            Start();

            config.Changed += Config_Changed;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.TimeChanged += OnTimeChanged;

            HandleLanguageChanged();
        }
        #endregion

        private void HandleLanguageChanged()
        {
            string languageId = config.options.Style.Language?.Value;
            string culture;
            switch (languageId)
            {
                case "en": culture = "en-US"; break;
                case "zh-TW": culture = "zh-TW"; break;
                case "ja": culture = "ja-JP"; break;
                case "ko": culture = "ko-KR"; break;
                default: languageId = "zh"; culture = "zh-CN"; break;
            }
            string source = $"/ProjectEye;component/Resources/Language/{languageId}.xaml";
            var resources = Application.Current.Resources;
            var mds = resources.MergedDictionaries;
            var loadedLanguage = mds.FirstOrDefault(dictionary => dictionary.Source?.OriginalString.Contains("/Resources/Language/") == true);
            if (loadedLanguage?.Source.OriginalString == source) return;

            var language = new ResourceDictionary { Source = new Uri(source, UriKind.RelativeOrAbsolute) };
            if (loadedLanguage != null)
            {
                mds.Remove(loadedLanguage);
            }
            mds.Add(language);
            resources[UIDefaultSetting.LanguageResourceKey] =
                System.Windows.Markup.XmlLanguage.GetLanguage(culture);
            systemResources.Init();
            OnLoadedLanguage?.Invoke(this, 0);
        }

        private void Config_Changed(object sender, EventArgs e)
        {
            var oldOptions = sender as OptionsModel;
            if (oldOptions.General.Data != config.options.General.Data)
            {
                if (config.options.General.Data)
                {
                    if (IsSystemUnavailable)
                        resumeStatistics = resumeLeaveDetection;
                    else if (leave_timer.IsEnabled)
                        StartStatistics();
                }
                else
                {
                    statistic.EndEyeSession();
                    statistic.Save();
                    useeye_timer.Stop();
                    resumeStatistics = false;
                }
            }
            if (!ReferenceEquals(workSchedule, config.options.Behavior.WorkSchedule))
            {
                workSchedule = config.options.Behavior.WorkSchedule;
                RefreshWorkSchedule();
            }
            if (oldOptions.General.IsTomatoMode != config.options.General.IsTomatoMode)
            {
                if (config.options.General.IsTomatoMode)
                {
                    //番茄时钟模式打开
                    DoStop(false);
                    Debug.WriteLine("番茄模式已启动，关闭计时休息提醒模式");
                }
                else if (workTimerRequested)
                {
                    DoStart();
                    Debug.WriteLine("番茄模式已关闭，恢复计时休息提醒模式");
                }
            }
            HandleLanguageChanged();
        }
        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionUnlock)
            {
                DispatchSystemChange(() => SetSystemState(locked: e.Reason == SessionSwitchReason.SessionLock));
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume)
            {
                DispatchSystemChange(() => SetSystemState(sleeping: e.Mode == PowerModes.Suspend));
            }
        }

        private void OnTimeChanged(object sender, EventArgs e)
        {
            DispatchSystemChange(UpdateWorkScheduleClock);
        }

        private void UpdateWorkScheduleClock()
        {
            scheduleTimer.Stop();
            RefreshWorkSchedule();
        }

        private bool RefreshWorkSchedule(bool startIfAllowed = true)
        {
            var now = DateTime.Now;
            if (!workSchedule.Enabled)
            {
                scheduleTimer.Stop();
            }
            else if (!scheduleTimer.IsEnabled)
            {
                long ticksToNextMinute = TimeSpan.TicksPerMinute - now.TimeOfDay.Ticks % TimeSpan.TicksPerMinute;
                scheduleTimer.Interval = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerMillisecond, ticksToNextMinute));
                scheduleTimer.Start();
            }

            var currentWindow = workSchedule.GetActiveStart(now);
            if (activeWorkWindow == currentWindow) return false;

            activeWorkWindow = currentWindow;
            work_timer.Stop();
            workTimerStopwatch.Reset();
            ResetPreAlertDecision();
            if (!restInProgress) DismissReminder(true);
            OnPause?.Invoke(this, 0);

            if (startIfAllowed && CanRunWorkTimer && !IsSystemUnavailable && !reminderActive)
            {
                StartWorkTimer(false);
                OnStart?.Invoke(this, 0);
            }
            return true;
        }

        private void DispatchSystemChange(Action update)
        {
            if (dispatcher.CheckAccess())
            {
                if (!dispatcher.HasShutdownStarted) update();
            }
            else
            {
                dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                {
                    if (!dispatcher.HasShutdownStarted) update();
                }));
            }
        }

        private void SetSystemState(bool? locked = null, bool? sleeping = null)
        {
            bool wasUnavailable = IsSystemUnavailable;
            sessionLocked = locked ?? sessionLocked;
            systemSleeping = sleeping ?? systemSleeping;
            if (wasUnavailable == IsSystemUnavailable) return;

            scheduleTimer.Stop();
            RefreshWorkSchedule(startIfAllowed: false);
            if (IsSystemUnavailable)
            {
                practiceReminder?.Close();
                resumeReturnDetection = back_timer.IsEnabled;
                resumeLeaveDetection = leave_timer.IsEnabled;
                resumeStatistics = useeye_timer.IsEnabled;
                if (reminderActive)
                {
                    workTimerStopwatch.Reset();
                    ResetPreAlertDecision();
                }
                DoStop();
                OnPause?.Invoke(this, 0);
            }
            else
            {
                SaveCursorPos();
                if (resumeReturnDetection) back_timer.Start();
                if (resumeLeaveDetection) leave_timer.Start();
                if (resumeStatistics) StartStatistics();
                if (CanRunWorkTimer)
                {
                    StartWorkTimer(config.options.Behavior.ResumeTimerAfterUnlock);
                    OnStart?.Invoke(this, 0);
                }
            }

            SystemAvailabilityChanged?.Invoke(!IsSystemUnavailable);
        }

        private void busy_timer_Tick(object sender, EventArgs e)
        {
            if (!CanHandleReminder()) return;
            int remaining = Math.Max(0, waitingSeconds - (int)waitingStopwatch.Elapsed.TotalSeconds);
            if (remaining > 0)
            {
                WaitingTimeChanged?.Invoke(remaining);
                return;
            }
            StopBusyListener();
            OnHandleTimeout?.Invoke(this, 0);
        }

        private void back_timer_Tick(object sender, EventArgs e)
        {
            if (IsCursorPosChanged())
            {
                Debug.WriteLine("用户回来了");
                back_timer.Stop();
                DoStart();
            }
            SaveCursorPos();
        }

        private void leave_timer_Tick(object sender, EventArgs e)
        {
            if (config.options.General.LeaveListener && !reminderActive && IsUserLeave())
            {
                //用户离开了电脑
                OnLeave();
            }
            SaveCursorPos();
        }

        private void date_timer_Tick(object sender, EventArgs e)
        {

            date_timer.Stop();
            if (!isDateTimerReset)
            {
                //重置统计时间
                StatisticData();
                //延迟2分钟后重置timer
                isDateTimerReset = true;
                date_timer.Interval = new TimeSpan(0, 2, 0);
                date_timer.Start();
            }
            else
            {
                UpdateDateTimer();
            }
        }

        #region 获取下一次休息剩余分钟数
        public double GetRestCountdownMinutes()
        {
            return Math.Max(0, (workInterval - workTimerStopwatch.Elapsed).TotalMinutes);
        }
        #endregion

        #region 获取提醒计时是否在运行
        public bool IsWorkTimerRun()
        {
            return work_timer?.IsEnabled == true && CanRunWorkTimer && !IsSystemUnavailable &&
                activeWorkWindow == workSchedule.GetActiveStart(DateTime.Now);
        }

        internal ReminderState GetReminderState(DateTime now)
        {
            if (systemSleeping) return ReminderState.Sleeping;
            if (sessionLocked) return ReminderState.Locked;
            if (config.options.General.IsTomatoMode) return ReminderState.Pomodoro;
            if (config.options.General.Noreset) return ReminderState.Paused;
            if (restInProgress) return ReminderState.Resting;
            if (reminderActive) return ReminderState.Waiting;
            if (back_timer?.IsEnabled == true) return ReminderState.Away;
            if (workSchedule == null) return ReminderState.Stopped;
            var currentWindow = workSchedule.GetActiveStart(now);
            if (!currentWindow.HasValue) return ReminderState.OutsideHours;
            return work_timer?.IsEnabled == true && CanRunWorkTimer && activeWorkWindow == currentWindow
                ? ReminderState.Counting : ReminderState.Stopped;
        }

        internal DateTime? GetNextWorkScheduleStart(DateTime now) => workSchedule?.GetNextStart(now);

        internal void RecordReminderOutcome(ReminderOutcome outcome)
        {
            LastReminderOutcome = outcome;
            LastReminderDecisionAt = DateTime.Now;
        }

        internal bool CanShowPreAlert()
        {
            return IsWorkTimerRun() && IsDeadlineInActiveWorkWindow(DateTime.Now.AddMinutes(GetRestCountdownMinutes()));
        }

        internal bool IsDeadlineInActiveWorkWindow(DateTime deadline) =>
            activeWorkWindow == workSchedule.GetActiveStart(deadline);
        #endregion

        #region 到达统计时间
        private void useeye_timer_Tick(object sender, EventArgs e)
        {
            StatisticData();
        }
        #endregion

        #region 统计数据
        private void StatisticData()
        {
            if (useeye_timer.IsEnabled && config.options.General.Data)
            {
                //更新用眼时长
                statistic.StatisticUseEyeData();
                statistic.CheckpointEyeSession();
                //数据持久化
                statistic.Save();
            }
        }
        #endregion

        #region 结束繁忙超时监听
        /// <summary>
        /// 结束繁忙超时监听
        /// </summary>
        public void StopBusyListener()
        {
            busy_timer.Stop();
            waitingStopwatch.Reset();
            waitingSeconds = 0;
            WaitingTimeChanged?.Invoke(null);
        }
        #endregion

        #region 进入离开状态
        /// <summary>
        /// 进入离开状态
        /// </summary>
        public void OnLeave()
        {
            Debug.WriteLine("用户离开了");
            workTimerRequested = false;
            DoStop();
            //启动back timer监听鼠标状态
            SaveCursorPos();
            back_timer.Start();
            //事件响应
            OnLeaveEvent?.Invoke(this, 0);
        }
        #endregion

        #region 停止主进程。退出程序时调用
        /// <summary>
        /// 停止主进程。退出程序时调用
        /// </summary>
        public void Exit()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;
            scheduleTimer?.Stop();
            OnPause?.Invoke(this, 0);
            screen.DisplaysChanged -= Screen_DisplaysChanged;
            if (date_timer != null)
            {
                date_timer.Stop();
                DoStop();
            }

            screen.Dispose();
            WindowManager.Close("TipWindow");
        }
        #endregion

        #region 启动主服务
        public void Start()
        {
            DoStart();
        }
        #endregion

        #region 暂停主服务
        /// <summary>
        /// 暂停主服务
        /// </summary>
        /// <param name="isStopStatistic">是否停止用眼统计，默认true</param>
        public void Pause(bool isStopStatistic = true)
        {
            workTimerRequested = false;
            if (IsSystemUnavailable && isStopStatistic)
            {
                resumeReturnDetection = resumeLeaveDetection = resumeStatistics = false;
            }
            DoStop(isStopStatistic);
            OnPause?.Invoke(this, 0);
        }
        #endregion

        #region 设置提醒间隔时间
        /// <summary>
        /// 设置提醒间隔时间，如果与当前计时器不一致时将重启计时
        /// </summary>
        /// <param name="minutes">间隔时间（分钟）</param>
        /// <returns>重启时返回TRUE</returns>
        public bool SetWarnTime(int minutes)
        {
            var interval = TimeSpan.FromMinutes(minutes);
            if (workInterval == interval) return false;
            workInterval = interval;
            return ReStart();
        }
        #endregion

        public bool ReStart()
        {
            RefreshWorkSchedule(startIfAllowed: false);
            if (!CanRunWorkTimer) return false;
            if (IsSystemUnavailable)
            {
                workTimerStopwatch.Reset();
                return false;
            }
            DoStop(stopTracking: false);
            DoStart();
            return true;
        }

        private bool CanRunWorkTimer => workTimerRequested && activeWorkWindow.HasValue &&
            !config.options.General.Noreset && !config.options.General.IsTomatoMode;

        private void DoStart()
        {
            workTimerRequested = true;
            RefreshWorkSchedule(startIfAllowed: false);
            if (IsSystemUnavailable)
            {
                resumeReturnDetection = false;
                resumeLeaveDetection = true;
                resumeStatistics = config.options.General.Data;
                workTimerStopwatch.Reset();
                return;
            }

            if (CanRunWorkTimer) StartWorkTimer(false);
            back_timer.Stop();
            SaveCursorPos();
            leave_timer.Start();
            StartStatistics();
            OnStart?.Invoke(this, 0);
        }

        private void StartWorkTimer(bool keepElapsed)
        {
            work_timer.Stop();
            if (!keepElapsed)
            {
                workTimerStopwatch.Reset();
                ResetPreAlertDecision();
            }
            var remaining = workInterval - workTimerStopwatch.Elapsed;
            work_timer.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
            workTimerStopwatch.Start();
            work_timer.Start();
        }

        private void StartStatistics()
        {
            if (config.options.General.Data && !useeye_timer.IsEnabled)
            {
                statistic.ResetStatisticTime();
                useeye_timer.Start();
            }
            if (!useeye_timer.IsEnabled) return;
            if (restInProgress || tomatoRestInProgress) statistic.BeginRecordedRest();
            else statistic.BeginEyeSession();
        }

        private void DoStop(bool stopTracking = true)
        {
            if (stopTracking || restInProgress) statistic.EndEyeSession();
            StatisticData();
            work_timer.Stop();
            workTimerStopwatch.Stop();
            if (stopTracking)
            {
                useeye_timer.Stop();
                leave_timer.Stop();
                back_timer.Stop();
            }
            DismissReminder(true);
        }

        internal bool CanHandleReminder()
        {
            RefreshWorkSchedule();
            return reminderActive && CanRunWorkTimer && !IsSystemUnavailable;
        }

        internal bool TryBeginRest()
        {
            if (!CanHandleReminder()) return false;
            restInProgress = true;
            statistic.EndEyeSession(beginningRest: true);
            statistic.Save();
            return true;
        }

        internal void BeginTomatoRest()
        {
            tomatoRestInProgress = true;
            statistic.EndEyeSession(beginningRest: true);
            statistic.Save();
        }

        internal void EndTomatoRest(bool completed)
        {
            if (!tomatoRestInProgress) return;
            tomatoRestInProgress = false;
            if (completed) statistic.CompleteEyeRest();
            else statistic.EndEyeSession();
            if (useeye_timer.IsEnabled && !IsSystemUnavailable) StartStatistics();
            statistic.Save();
        }

        internal bool TryShowPracticeReminder() => OpenPracticeReminder(report =>
        {
            var window = new CompactTipWindow();
            window.PreparePractice();
            window.Closed += (sender, args) => report(window.PracticeState);
            return window;
        });

        internal bool OpenPracticeReminder(Func<Action<ReminderPracticeState>, Window> create)
        {
            if (IsSystemUnavailable || reminderActive)
            {
                PracticeState = ReminderPracticeState.Unavailable;
                return false;
            }
            if (practiceReminder != null) return true;

            var outcome = ReminderPracticeState.Interrupted;
            var window = create(result =>
            {
                if (result != ReminderPracticeState.Open) outcome = result;
            });
            if (window == null)
            {
                PracticeState = ReminderPracticeState.Unavailable;
                return false;
            }
            window.Closed += (sender, args) =>
            {
                practiceReminder = null;
                PracticeState = outcome;
            };
            practiceReminder = window;
            PracticeState = ReminderPracticeState.Open;
            window.Show();
            (window as CompactTipWindow)?.Position();
            return true;
        }

        internal void ResetPracticeReminder()
        {
            practiceReminder?.Close();
            PracticeState = ReminderPracticeState.Ready;
        }

        internal void FinishReminder(bool completedRest = false)
        {
            if (!reminderActive) return;
            if (completedRest) statistic.CompleteEyeRest();
            statistic.Save();
            DismissReminder(false);
            if (useeye_timer.IsEnabled) StartStatistics();
            ReStart();
        }

        private void DismissReminder(bool immediately)
        {
            if (!reminderActive) return;
            bool wasResting = restInProgress;
            reminderActive = false;
            restInProgress = false;
            StopBusyListener();
            HideReminder?.Invoke(immediately);
            if (immediately && wasResting && useeye_timer.IsEnabled && !IsSystemUnavailable)
            {
                statistic.EndEyeSession();
                StartStatistics();
            }
        }

        private void timer_Tick(object sender, EventArgs e)
        {
            if (RefreshWorkSchedule()) return;
            work_timer.Stop();
            workTimerStopwatch.Stop();

            if (IsSystemUnavailable || !CanRunWorkTimer) return;
            var outcome = config.options.Style.IsPreAlert && preAlertAction == PreAlertAction.Break
                ? ReminderOutcome.PreAlertSkip : GetSuppressionReason();
            if (outcome != ReminderOutcome.None)
            {
                RecordReminderOutcome(outcome);
                statistic.Add(StatisticType.SkipCount, 1);
                StartWorkTimer(false);
                OnReStartTimer?.Invoke(this, 0);
                return;
            }

            practiceReminder?.Close();
            reminderActive = true;
            RecordReminderOutcome(ReminderOutcome.Shown);
            waitingSeconds = config.options.Behavior.ReminderWaitSeconds;
            WaitingTimeChanged?.Invoke(waitingSeconds > 0 ? (int?)waitingSeconds : null);
            ShowReminder?.Invoke();
            if (waitingSeconds > 0)
            {
                waitingStopwatch.Start();
                busy_timer.Start();
            }
        }

        #region 程序退出 Event
        private void app_Exit(object sender, ExitEventArgs e)
        {
            Exit();
        }
        #endregion

        #region 保存光标坐标
        /// <summary>
        /// 保存光标坐标
        /// </summary>
        private void SaveCursorPos()
        {
            Win32APIHelper.GetCursorPos(out Point point);
            cache["CursorPos"] = point.ToString();
        }
        #endregion

        #region 指示光标是否变化了
        /// <summary>
        /// 指示光标是否变化了
        /// </summary>
        /// <returns></returns>
        private bool IsCursorPosChanged()
        {
            Win32APIHelper.GetCursorPos(out Point point);
            var beforePos = cache["CursorPos"];
            if (beforePos == null)
            {
                return true;
            }
            return !(beforePos.ToString() == point.ToString());
        }
        #endregion

        #region 指示用户是否离开了电脑
        /// <summary>
        /// 指示用户是否离开了电脑
        /// </summary>
        /// <returns></returns>
        private bool IsUserLeave()
        {

            if (!IsCursorPosChanged() && !AudioHelper.IsWindowsPlayingSound())
            {
                //鼠标没动且电脑没在播放声音
                return true;
            }
            return false;
        }

        #endregion

        #region 设置预提醒状态
        public void SetPreAlertAction(PreAlertAction preAlertAction)
        {
            this.preAlertAction = preAlertAction;
            HasPreAlertDecision = true;
        }

        private void ResetPreAlertDecision()
        {
            preAlertAction = PreAlertAction.Goto;
            HasPreAlertDecision = false;
        }
        #endregion

        #region 是否跳过本次休息
        /// <summary>
        /// 是否跳过本次休息
        /// </summary>
        /// <returns>true跳过，false不跳过</returns>
        public bool IsBreakReset() => config.options.General.Noreset || GetSuppressionReason() != ReminderOutcome.None;

        private ReminderOutcome GetSuppressionReason(bool? foregroundIsFullscreen = null)
        {
            theme.HandleDarkMode();

            if (config.options.Behavior.IsFullScreenBreak &&
                (foregroundIsFullscreen ?? Win32APIHelper.GetFocusWindowInfo().IsFullScreen))
            {
                return ReminderOutcome.Fullscreen;
            }

            if (config.options.Behavior.IsBreakProgressList)
            {
                foreach (Process process in Process.GetProcesses())
                {
                    try
                    {
                        if (config.options.Behavior.BreakProgressList.Contains(process.ProcessName))
                        {
                            return ReminderOutcome.ConfiguredProgram;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            return ReminderOutcome.None;
        }
        #endregion

        #region 创建全屏提示窗口
        private void Screen_DisplaysChanged(object sender, EventArgs e)
        {
            CreateTipWindows();
        }

        /// <summary>
        /// 创建全屏提示窗口
        /// </summary>
        public void CreateTipWindows()
        {
            WindowManager.RefreshTipWindows(reminderActive);
        }
        #endregion

        #region 更新日期更改计时时间
        /// <summary>
        /// 更新日期更改计时时间
        /// </summary>
        private void UpdateDateTimer()
        {

            DateTime now = DateTime.Now;
            DateTime morrow = new DateTime(now.Year, now.Month, now.Day, 23, 59, 0);
            int diffseconds = (int)morrow.Subtract(now).TotalSeconds;
            if (diffseconds < 0)
            {
                diffseconds = 0;
            }
            date_timer.Interval = new TimeSpan(0, 0, diffseconds);
            date_timer.Start();
            isDateTimerReset = false;
        }
        #endregion
    }
}
