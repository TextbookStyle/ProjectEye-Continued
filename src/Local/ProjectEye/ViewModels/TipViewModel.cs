using Project1.UI.Controls;
using ProjectEye.Core;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using ProjectEye.Views;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace ProjectEye.ViewModels
{
    public class TipViewModel : TipModel, IViewModel
    {
        public string ScreenName { get; set; }
        public Window WindowInstance { get; set; }

        /// <summary>
        /// 休息命令
        /// </summary>
        public Command resetCommand { get; set; }
        /// <summary>
        /// 跳过命令
        /// </summary>
        public Command busyCommand { get; set; }

        private readonly RestService reset;
        private readonly SoundService sound;
        private readonly ConfigService config;
        private readonly StatisticService statistic;
        private readonly MainService main;
        private readonly KeyboardShortcutsService keyboardShortcuts;
        private readonly PreAlertService preAlert;
        private readonly ThemeService theme;
        private readonly Dictionary<Window, string> windows = new Dictionary<Window, string>();
        private bool reminderVisible;
        private bool awaitingChoice;

        public event ViewModelEventHandler ChangedEvent;

        public TipViewModel(RestService reset,
            SoundService sound,
            ConfigService config,
            StatisticService statistic,
            MainService main,
            App app,
            KeyboardShortcutsService keyboardShortcuts,
            PreAlertService preAlert,
            ThemeService theme)
        {
            this.reset = reset;
            this.reset.TimeChanged += new RestEventHandler(timeChanged);
            this.reset.RestCompleted += new RestEventHandler(resetCompleted);

            this.sound = sound;
            this.config = config;
            this.config.Changed += config_Changed;


            resetCommand = new Command(new Action<object>(resetCommand_action));
            busyCommand = new Command(new Action<object>(busyCommand_action));

            this.statistic = statistic;

            this.main = main;
            this.keyboardShortcuts = keyboardShortcuts;
            this.preAlert = preAlert;
            this.theme = theme;
            theme.OnChangedTheme += Theme_OnChangedTheme;
            ChangedEvent += TipViewModel_ChangedEvent;
            main.OnHandleTimeout += Main_OnHandleTimeout;
            LoadConfig();

        }

        private void Main_OnHandleTimeout(object service, int msg)
        {
            if (config.options.Behavior.IsHandleTimeoutRest)
            {
                //  进入休息状态
                resetCommand_action(null);
            }
            else
            {
                //关闭窗口
                WindowManager.Hide("TipWindow");
                //进入离开状态
                main.OnLeave();
            }
        }

        private void Theme_OnChangedTheme(string OldThemeName, string NewThemeName)
        {
            foreach (var window in windows)
            {
                RefreshLayout(window.Key, window.Value);
            }
        }

        private void TipViewModel_ChangedEvent()
        {
            windows.Add(WindowInstance, ScreenName);
            RefreshLayout(WindowInstance, ScreenName);
            WindowInstance.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(WindowInstance_KeyDown), true);
            WindowInstance.IsVisibleChanged += TipVisibilityChanged;
            WindowInstance.Closed += TipClosed;
            (WindowInstance as Project1UIWindow).OnWShow += TipViewModel_OnWShow;
        }

        private void TipViewModel_OnWShow(object sender, EventArgs e)
        {
            if (reminderVisible)
            {
                return;
            }
            reminderVisible = true;
            awaitingChoice = true;
            UpdateVariable();
            HandleAutoAction();
            if (awaitingChoice)
            {
                keyboardShortcuts.StartListening();
            }
        }

        private void WindowInstance_KeyDown(object sender, KeyEventArgs e)
        {
            if (keyboardShortcuts.Execute(e))
            {
                e.Handled = true;
            }
        }

        private void TipVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            StopListeningIfHidden();
        }

        private void TipClosed(object sender, EventArgs e)
        {
            windows.Remove((Window)sender);
            StopListeningIfHidden();
        }

        private void StopListeningIfHidden()
        {
            if (reminderVisible && !windows.Keys.Any(window => window.IsVisible))
            {
                reminderVisible = false;
                awaitingChoice = false;
                keyboardShortcuts.StopListening();
            }
        }

        private void UpdateVariable()
        {
            try
            {
                COUNTDOWN = config.options.General.RestTime;
                //提醒间隔变量
                T = config.options.General.WarnTime.ToString();
                //当前时间
                TIME = DateTime.Now.ToString();
                //年
                Y = DateTime.Now.ToString("yyyy");
                //月
                M = DateTime.Now.ToString("MM");
                //日
                D = DateTime.Now.ToString("dd");
                //时
                H = DateTime.Now.ToString("HH");
                //分
                MINUTES = DateTime.Now.ToString("mm");
                //今日用眼时长
                TWT = statistic.GetTodayData().WorkingTime.ToString();
                //今日休息时长
                TRT = statistic.GetTodayData().ResetTime.ToString();
                //今日跳过次数
                TSC = statistic.GetTodayData().SkipCount.ToString();
            }
            catch (Exception ex)
            {
                LogHelper.Error("UpdateVariable Fail,Exception message:" + ex.Message);
            }
        }
        internal void RefreshLayout(Window window, string screenName)
        {
            var layout = theme.LoadTipWindowUI(config.options.Style.Theme.ThemeName, screenName);
            window.Content = TipLayoutRenderer.Create(layout, this, window, resetCommand, busyCommand);
        }

        //加载配置
        private void LoadConfig()
        {
            //创建快捷键命令
            keyboardShortcuts.SetBindings(config.options.KeyboardShortcuts.Reset, resetCommand,
                config.options.KeyboardShortcuts.NoReset, busyCommand);
            //动画开关
            IsAnimation = config.options.Style.IsAnimation;

            //动画类型
            WindowAnimationType = config.options.Style.TipWindowAnimation.AnimationType;

            //鼠标穿透
            IsThruWindow = config.options.Style.IsThruTipWindow;

        }

        //配置文件被修改时
        private void config_Changed(object sender, EventArgs e)
        {
            LoadConfig();
        }

        private void resetCompleted(object sender, int timed)
        {
            //休息结束
            Init();
            //播放提示音
            if (config.options.General.Sound)
            {
                sound.Play();
            }
            //重启计时
            main.ReStart();
        }

        private void Init()
        {
            COUNTDOWN = 20;
            CountDownVisibility = System.Windows.Visibility.Hidden;
            TakeButtonVisibility = System.Windows.Visibility.Visible;
        }

        private void resetCommand_action(object obj)
        {
            if (!awaitingChoice)
            {
                return;
            }
            awaitingChoice = false;
            keyboardShortcuts.StopListening();
            main.StopBusyListener();
            CountDownVisibility = System.Windows.Visibility.Visible;
            TakeButtonVisibility = System.Windows.Visibility.Hidden;
            reset.Start();
            if (config.options.General.Data)
            {
                statistic.Add(StatisticType.ResetTime, config.options.General.RestTime);
            }
        }
        private void busyCommand_action(object obj)
        {
            if (!awaitingChoice || config.options.Behavior.IsDisabledSkip)
            {
                return;
            }
            awaitingChoice = false;
            keyboardShortcuts.StopListening();
            main.StopBusyListener();
            main.ReStart();
            WindowManager.Hide("TipWindow");
            if (config.options.General.Data)
            {
                statistic.Add(StatisticType.SkipCount, 1);
            }
        }
        private void timeChanged(object sender, int timed)
        {
            COUNTDOWN = timed;

        }

        ///// <summary>
        ///// 窗口监听
        ///// </summary>
        //private void WindowsListener()
        //{
        //    var windows = WindowManager.GetWindows("TipWindow");
        //    foreach (var window in windows)
        //    {
        //        window.Activated += Window_Activated;
        //        window.KeyDown += Window_KeyDown;
        //    }
        //}




        /// <summary>
        /// 处理自动操作
        /// </summary>
        private void HandleAutoAction()
        {
            //询问
            if (!config.options.Style.IsTipAsk)
            {
                //进入休息
                resetCommand_action(null);
                return;
            }
            //预提醒
            if (config.options.Style.IsPreAlert)
            {
                if (preAlert.PreAlertAction == PreAlertAction.Goto)
                {
                    //进入休息
                    resetCommand_action(null);
                    return;
                }
            }
            //禁用跳过休息
            if (config.options.Behavior.IsDisabledSkip)
            {
                //进入休息
                resetCommand_action(null);
                return;
            }

        }

        public void OnChanged()
        {
            ChangedEvent?.Invoke();
        }
    }
}
