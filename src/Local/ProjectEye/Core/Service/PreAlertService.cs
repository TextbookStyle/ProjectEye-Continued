using Project1.UI.Controls;
using ProjectEye.Core.Models.Options;
using ProjectEye.Models;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;

namespace ProjectEye.Core.Service
{
    /// <summary>
    /// 预提醒操作类型
    /// </summary>
    public enum PreAlertAction
    {
        /// <summary>
        /// 继续
        /// </summary>
        Goto,
        /// <summary>
        /// 跳过
        /// </summary>
        Break
    }
    public class PreAlertModel : UINotifyPropertyChanged
    {
        private string Title_;
        public string Title
        {
            get
            {
                return Title_;
            }
            set
            {
                Title_ = value;
                OnPropertyChanged();
            }
        }
        private string Subtitle_;
        public string Subtitle
        {
            get
            {
                return Subtitle_;
            }
            set
            {
                Subtitle_ = value;
                OnPropertyChanged();
            }
        }
        private string Message_;
        public string Message
        {
            get
            {
                return Message_;
            }
            set
            {
                Message_ = value;
                OnPropertyChanged();
            }
        }
    }
    public class PreAlertService : IService
    {
        private readonly ConfigService config;
        private readonly MainService main;
        private readonly StatisticService statistic;
        private readonly SoundService sound;

        private DispatcherTimer preAlertTimer;
        private PreAlertAction PreAlertAction_;
        /// <summary>
        /// 获取预提醒操作
        /// </summary>
        public PreAlertAction PreAlertAction
        {
            get
            {
                return PreAlertAction_;
            }
        }
        private Project1UIToast alertToast;
        private DispatcherTimer alertCountdown;
        /// <summary>
        /// 预提醒剩余秒数
        /// </summary>
        private int preAlertHasTime;
        public PreAlertService(ConfigService config,
            MainService main,
            StatisticService statistic,
            SoundService sound)
        {
            this.config = config;
            this.main = main;
            this.statistic = statistic;
            this.sound = sound;

            main.OnReStartTimer += (sender, args) => InitPreAlert();
            main.OnStart += (sender, args) => InitPreAlert();
            main.OnLeaveEvent += (sender, args) => StopPreAlert();
            main.OnPause += (sender, args) => StopPreAlert();
            main.ShowReminder += StopPreAlert;
            config.Changed += Config_Changed;
        }

        private void Config_Changed(object sender, EventArgs e)
        {
            var oldOptions = (ProjectEye.Core.Models.Options.OptionsModel)sender;
            if (config.options.Style.IsPreAlert != oldOptions.Style.IsPreAlert ||
                config.options.Style.PreAlertTime != oldOptions.Style.PreAlertTime ||
                config.options.General.IsTomatoMode != oldOptions.General.IsTomatoMode)
            {
                InitPreAlert();
            }
        }

        public void Init()
        {
            InitPreAlert();
        }

        private void InitPreAlert()
        {
            StopPreAlert();
            if (!config.options.Style.IsPreAlert || !main.IsWorkTimerRun() || main.HasPreAlertDecision) return;

            if (preAlertTimer == null)
            {
                preAlertTimer = new DispatcherTimer();
                preAlertTimer.Tick += preAlertTimer_Tick;
            }
            double seconds = main.GetRestCountdownMinutes() * 60 - config.options.Style.PreAlertTime;
            preAlertTimer.Interval = TimeSpan.FromSeconds(Math.Max(0, seconds));
            preAlertTimer.Start();
        }

        private void StopPreAlert()
        {
            preAlertTimer?.Stop();
            alertCountdown?.Stop();
            if (alertToast != null)
            {
                alertToast.Hide();
                alertToast = null;
            }
        }

        private void preAlertTimer_Tick(object sender, EventArgs e)
        {
            preAlertTimer.Stop();
            if (!main.CanShowPreAlert() || main.HasPreAlertDecision) return;

            if (main.IsBreakReset())
            {
                //跳过本次
                SetPreAlertAction(PreAlertAction.Break);
            }
            else
            {
                //预提醒弹出

                int duration = Math.Min(config.options.Style.PreAlertTime, (int)Math.Ceiling(main.GetRestCountdownMinutes() * 60));
                if (duration < 1) return;
                preAlertHasTime = duration;

                //通知数据模型
                var toastModel = new PreAlertModel();
                ParseModel(toastModel);

                //通知弹窗
                var toast = alertToast = new Project1UIToast();
                if (config.options.Style.PreAlertIcon != "")
                {
                    toast.SetIcon(config.options.Style.PreAlertIcon);
                }
                toast.OnAutoHide += Toast_OnAutoHide;
                var resources = Application.Current.Resources;
                var accept = (string)resources["Lang_Yes"];
                toast.OnButtonClick += (name, senderToast) => HandleToastChoice(senderToast, name == accept);
                var buttons = config.options.Behavior.IsDisabledSkip
                    ? new[] { accept }
                    : new[] { accept, (string)resources["Lang_Skipthebreak"] };
                toast.Alert(toastModel, duration, buttons);

                //播放通知提示音
                if (config.options.Style.IsPreAlertSound)
                {
                    sound.Play();
                }

                //计时器
                var timer = alertCountdown = new DispatcherTimer();
                timer.Interval = new TimeSpan(0, 0, 1);
                timer.Tick += (ee, cc) =>
                {
                    preAlertHasTime--;
                    ParseModel(toastModel);
                    if (preAlertHasTime <= 0)
                    {
                        timer.Stop();
                    }
                };
                timer.Start();
            }
        }

        /// <summary>
        /// 通知按钮被点击
        /// </summary>
        private void HandleToastChoice(Project1UIToast sender, bool accepted)
        {
            if (sender != alertToast) return;
            StopPreAlert();
            if (accepted)
            {
                SetPreAlertAction(PreAlertAction.Goto);
            }
            else
            {
                //跳过本次
                SetPreAlertAction(PreAlertAction.Break);
            }
        }

        private void Toast_OnAutoHide(Project1UIToast sender, int type = 0)
        {
            if (sender != alertToast) return;
            alertToast = null;
            alertCountdown?.Stop();
            //没有点击操作自动关闭时
            if (!sender.IsButtonClicked)
            {
                if (config.options.Behavior.IsDisabledSkip)
                {
                    //禁用了跳过休息
                    SetPreAlertAction(PreAlertAction.Goto);
                }
                else if (config.options.Style.PreAlertAction.Value == "1")
                {
                    //进入本次休息
                    SetPreAlertAction(PreAlertAction.Goto);
                }
                else if (config.options.Style.PreAlertAction.Value == "2")
                {
                    //跳过本次休息
                    SetPreAlertAction(PreAlertAction.Break);
                }
            }
        }

        private void SetPreAlertAction(PreAlertAction preAlertAction)
        {
            //设置预提醒行为
            this.PreAlertAction_ = preAlertAction;
            main.SetPreAlertAction(preAlertAction);
        }

        private void ParseModel(PreAlertModel model)
        {
            model.Title = ParseContent(config.options.Style.PreAlertTitle);
            model.Subtitle = ParseContent(SystemResourcesService.LocalizeDefaultText(
                config.options.Style.PreAlertSubtitle, StyleModel.DefaultPreAlertSubtitle, "Lang_DefaultPreAlertSubtitle"));
            model.Message = ParseContent(SystemResourcesService.LocalizeDefaultText(
                config.options.Style.PreAlertMessage, StyleModel.DefaultPreAlertMessage, "Lang_DefaultPreAlertMessage"));
        }
        /// <summary>
        /// 解析文本中的变量
        /// </summary>
        /// <param name="tipContent"></param>
        /// <returns></returns>
        private string ParseContent(string tipContent)
        {
            string pattern = @"\{(?<value>[a-zA-Z]*?)\}";
            var variableArray = Regex.Matches(tipContent ?? string.Empty, pattern)
                 .OfType<Match>()
                 .Select(m => m.Value)
                 .Distinct();
            foreach (string variable in variableArray)
            {
                string replace = "";
                switch (variable)
                {
                    case "{t}":
                        replace = preAlertHasTime.ToString();
                        break;

                    case "{twt}":
                        //今日用眼时长
                        replace = statistic.GetTodayData().WorkingTime.ToString();
                        break;
                    case "{trt}":
                        //今日休息时长
                        replace = statistic.GetTodayData().ResetTime.ToString();
                        break;
                    case "{tsc}":
                        //今日跳过次数
                        replace = statistic.GetTodayData().SkipCount.ToString();
                        break;
                }
                if (!string.IsNullOrEmpty(replace))
                {
                    tipContent = tipContent.Replace(variable, replace);
                }
            }
            return tipContent;
        }
    }
}
