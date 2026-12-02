using Project1.UI.Controls;
using ProjectEye.Core.Models.Options;
using ProjectEye.Database;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace ProjectEye.Core.Service
{
    /// <summary>
    /// 番茄时钟模式服务
    /// </summary>
    public class TomatoService : IService
    {
        private readonly ConfigService config;
        private readonly BackgroundWorkerService backgroundWorker;
        private readonly TrayService tray;
        private readonly SoundService sound;
        private readonly MainService main;
        private readonly StatisticService statistic;

        private DispatcherTimer workTimer;
        private DispatcherTimer restTimer;
        private DispatcherTimer icorefreshTimer;

        private int workCount = 0;
        private int restartCount = -1;
        private DispatcherTimer pausedPhase;
        private TimeSpan phaseDuration;
        private bool waitToStart;
        private int refreshTick = 1;

        private Project1UIToast worktoast;
        private Project1UIToast restToast;
        private Stopwatch timerWatcher;
        public TomatoService(
            ConfigService config,
            BackgroundWorkerService backgroundWorker,
            TrayService tray,
            SoundService sound,
            MainService main,
            StatisticService statistic)
        {
            this.config = config;
            this.backgroundWorker = backgroundWorker;
            this.tray = tray;
            this.sound = sound;
            this.main = main;
            this.statistic = statistic;

            timerWatcher = new Stopwatch();
        }

        #region init service
        public void Init()
        {
            backgroundWorker.Enqueue(() => CreateMonthlyData(DateTime.Today));

            config.Changed += Config_Changed;
            tray.MouseClickTrayIcon += Tray_MouseClickTrayIcon;
            tray.MouseMoveTrayIcon += Tray_MouseMoveTrayIcon;
            //工作计时器
            workTimer = new DispatcherTimer();
            workTimer.Tick += WorkTimer_Tick;
            workTimer.Interval = new TimeSpan(0, config.options.Tomato.WorkMinutes, 0);
            //休息计时器
            restTimer = new DispatcherTimer();
            restTimer.Tick += RestTimer_Tick; ;
            restTimer.Interval = new TimeSpan(0, config.options.Tomato.ShortRestMinutes, 0);

            icorefreshTimer = new DispatcherTimer();
            icorefreshTimer.Tick += icorefreshTimer_Tick; ;

            /****调试模式代码****/
#if DEBUG
            workTimer.Interval = new TimeSpan(0, 0, 25);
            restTimer.Interval = new TimeSpan(0, 0, 5);
#endif

            main.OnLeaveEvent += Main_OnLeaveEvent;
            main.SystemAvailabilityChanged += OnSystemAvailabilityChanged;
        }











        #endregion

        #region event
        private void Main_OnLeaveEvent(object service, int msg)
        {
            if (config.options.General.IsTomatoMode) Close();
        }
        private void Config_Changed(object sender, EventArgs e)
        {
            var oldOptions = sender as OptionsModel;
            if (oldOptions.General.IsTomatoMode != config.options.General.IsTomatoMode)
            {
                if (config.options.General.IsTomatoMode)
                {
                    //启动番茄
                    Start();
                    //重置工作次数
                    workCount = 0;
                    //重启计次
                    restartCount++;
                    if (restartCount > 0)
                    {
                        //统计数据
                        statistic.RecordTomato(restart: true);
                    }
                }
                else
                {
                    //关闭番茄
                    Close();
                }
            }
        }
        private void Tray_MouseClickTrayIcon(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (config.options.General.IsTomatoMode && e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                RestDone();
            }
        }
        private void WorkTimer_Tick(object sender, EventArgs e)
        {
            //工作时间已完成

            //string tip = $"已结束本次工作时间，请休息{config.options.Tomato.ShortRestMinutes}分钟，我会在下一次工作开始时再次提醒您。";
            string tip = Application.Current.Resources["Lang_TomatoWorkfinishTip2"].ToString().Replace("{x}", config.options.Tomato.ShortRestMinutes.ToString());
            string subtitle = "";
            //停止工作
            workTimer.Stop();
            timerWatcher.Stop();
            //计次
            workCount++;
            if (workCount == 4)
            {
                //第四次工作完成，长休息
                restTimer.Interval = new TimeSpan(0, config.options.Tomato.LongRestMinutes, 0);
#if DEBUG
                restTimer.Interval = new TimeSpan(0, 0, 10);
#endif
                //tip = $"获得一个番茄！完成了一组工作，请休息{config.options.Tomato.LongRestMinutes}分钟，我会在下一次工作开始时再次提醒您。";
                string tip1 = Application.Current.Resources["Lang_TomatoWorkfinishTip1"].ToString().Replace("{x}", config.options.Tomato.LongRestMinutes.ToString());
                tip = $"{Application.Current.Resources["Lang_Getatomato"]}{tip1}";

                subtitle = $"{Application.Current.Resources["Lang_Great"]}";

                statistic.RecordTomato(restart: false);
                statistic.Save();
            }


            //进入休息时间
            main.BeginTomatoRest();
            refreshTick = 1;
            phaseDuration = restTimer.Interval;
            restTimer.Start();
            timerWatcher.Restart();

            //  启动图标更新
            tray.UpdateIcon("green-tomato-1");
            icorefreshTimer.Interval = new TimeSpan(0, 0, Math.Max(1, (int)phaseDuration.TotalSeconds / 10));
            icorefreshTimer.Start();


            if (config.options.Tomato.IsEnabledInteractiveModel)
            {
                Dialog($"{Application.Current.Resources["Lang_TomatoTimer"]}", tip, subtitle);
            }
            else
            {
                tray.BalloonTipIcon($"{Application.Current.Resources["Lang_Tomato"]} · {workCount}/4", tip);
            }
        }
        private void RestTimer_Tick(object sender, EventArgs e)
        {
            //休息已完成
            EndRest(completed: true);
        }
        private void Tray_MouseMoveTrayIcon(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (config.options.General.IsTomatoMode)
            {
                if (workTimer.IsEnabled)
                {
                    //工作中
                    string timestr = string.Format("{0:F}", Math.Max(0, (phaseDuration - timerWatcher.Elapsed).TotalMinutes));
                    tray.SetText($"{Application.Current.Resources["Lang_Tomato"]} · [{(workCount + 1)}/4] {Application.Current.Resources["Lang_Workingtime"]}\r\n{Application.Current.Resources["Lang_Remainingtime"]}: {timestr} {Application.Current.Resources["Lang_Minutes"]}");
                }
                if (restTimer.IsEnabled)
                {
                    //休息中
                    string timestr = string.Format("{0:F}", Math.Max(0, (phaseDuration - timerWatcher.Elapsed).TotalMinutes));
                    tray.SetText($"{Application.Current.Resources["Lang_Tomato"]} · [{(workCount + 1)}/4] {Application.Current.Resources["Lang_Breakingtime"]}\r\n{Application.Current.Resources["Lang_Remainingtime"]}: {timestr} {Application.Current.Resources["Lang_Minutes"]}");
                }
            }
        }

        private void OnSystemAvailabilityChanged(bool available)
        {
            if (!config.options.General.IsTomatoMode) return;
            if (!available)
            {
                pausedPhase = workTimer.IsEnabled ? workTimer : restTimer.IsEnabled ? restTimer : null;
                pausedPhase?.Stop();
                timerWatcher.Stop();
                icorefreshTimer.Stop();
                waitToStart |= worktoast != null;
                DismissToasts();
                return;
            }
            if (pausedPhase != null)
            {
                bool keepElapsed = config.options.Behavior.ResumeTimerAfterUnlock;
                if (!keepElapsed)
                {
                    timerWatcher.Reset();
                    refreshTick = 1;
                    tray.UpdateIcon(pausedPhase == workTimer ? "red-tomato-10" : "green-tomato-1");
                }
                var remaining = phaseDuration - timerWatcher.Elapsed;
                pausedPhase.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
                timerWatcher.Start();
                pausedPhase.Start();
                pausedPhase = null;
                if (refreshTick < 10) icorefreshTimer.Start();
            }
            else if (waitToStart)
            {
                waitToStart = false;
                Start();
            }
        }

        private void DismissToasts()
        {
            var startNotification = worktoast;
            var restNotification = restToast;
            worktoast = restToast = null;
            startNotification?.Hide();
            restNotification?.Hide();
        }

        private void icorefreshTimer_Tick(object sender, EventArgs e)
        {
            refreshTick++;
            if (refreshTick >= 10)
            {
                icorefreshTimer.Stop();
            }
            else
            {
                //  更新图标
                tray.UpdateIcon((restTimer.IsEnabled ? "green-tomato-" + refreshTick : "red-tomato-" + (10 - refreshTick)));
            }

        }

        #endregion

        #region function

        #region 启动番茄时钟
        public void Start()
        {
            if (main.IsSystemUnavailable)
            {
                waitToStart = true;
                return;
            }
            DismissToasts();
            workTimer.Interval = new TimeSpan(0, config.options.Tomato.WorkMinutes, 0);
            restTimer.Interval = new TimeSpan(0, config.options.Tomato.ShortRestMinutes, 0);

            //播放提示音
            if (config.options.Tomato.IsWorkStartSound)
            {
                sound.Play(Enums.SoundType.TomatoWorkStartSound);
            }

            //  交互模式
            if (config.options.Tomato.IsEnabledInteractiveModel)
            {
                WorkDialog();
            }
            else
            {
                refreshTick = 1;
                phaseDuration = workTimer.Interval;
                workTimer.Start();
                timerWatcher.Restart();
                tray.UpdateIcon("red-tomato-10");
                icorefreshTimer.Interval = new TimeSpan(0, 0, config.options.Tomato.WorkMinutes * 60 / 10);
                icorefreshTimer.Start();
            }
        }
        #endregion

        #region 关闭番茄时钟
        public void Close()
        {
            workCount = 0;
            restartCount++;
            refreshTick = 1;
            pausedPhase = null;
            waitToStart = false;
            timerWatcher.Stop();
            DismissToasts();
            workTimer.Stop();
            restTimer.Stop();
            main.EndTomatoRest(completed: false);
            icorefreshTimer.Stop();
            config.SaveOldOptions();
            config.options.General.IsTomatoMode = false;
            config.OnChanged();
            statistic.Save();
        }
        #endregion

        #region 休息结束
        public void RestDone() => EndRest(completed: false);

        private void EndRest(bool completed)
        {
            if (restTimer.IsEnabled)
            {
                Debug.WriteLine("结束番茄时钟休息");
                //停止休息计时
                restTimer.Stop();
                timerWatcher.Stop();
                main.EndTomatoRest(completed);
                if (workCount == 4)
                {
                    //重置工作计次
                    workCount = 0;
                    //重置休息时间
                    restTimer.Interval = new TimeSpan(0, config.options.Tomato.ShortRestMinutes, 0);
#if DEBUG
                    restTimer.Interval = new TimeSpan(0, 0, 5);
#endif
                    //统计数据
                    statistic.RecordTomato(restart: false);
                }

                //继续
                Start();
            }
        }
        #endregion

        #region 创建本月数据
        /// <summary>
        /// 创建本月的数据
        /// </summary>
        private void CreateMonthlyData(DateTime dateTime)
        {
            int days = DateTime.DaysInMonth(dateTime.Year, dateTime.Month);
            int today = dateTime.Day;
            StatisticContext.Write(db =>
            {
                for (int i = 0; i < days; i++)
                {
                    var date = dateTime.AddDays(-today + (i + 1)).Date;
                    if (db.Tomatos.Where(m => m.Date == date).Count() == 0)
                    {
                        //补上缺少的日期
                        db.Tomatos.Add(new Models.Statistic.TomatoModel()
                        {
                            Date = date,
                            RestartCount = 0,
                            TomatoCount = 0
                        });
                    }
                }
            });
        }
        #endregion

        #region 查找日期范围内的数据
        /// <summary>
        /// 查找范围内的数据
        /// </summary>
        /// <param name="startDate">开始日期</param>
        /// <param name="endDate">结束日期</param>
        /// <returns></returns>
        public List<Models.Statistic.TomatoModel> GetData(DateTime startDate, DateTime endDate)
        {
            startDate = startDate.AddDays(-1);
            return StatisticContext.ReadRows(db =>
            {
                if (db.Tomatos.Where(m => m.Date == endDate.Date).Count() == 0)
                {
                    CreateMonthlyData(endDate);
                }
                return db.Tomatos.Where(m => m.Date > startDate && m.Date <= endDate).OrderBy(m => m.Date).ToList();
            });
        }
        #endregion
        #region 获取某月的数据
        /// <summary>
        /// 获取某月的数据
        /// </summary>
        /// <param name="year">年</param>
        /// <param name="month">月</param>
        /// <returns></returns>
        public List<Models.Statistic.TomatoModel> GetData(int year = 0, int month = 0)
        {
            if (year == 0)
            {
                year = DateTime.Now.Year;
            }
            if (month == 0)
            {
                month = DateTime.Now.Month;
            }
            return StatisticContext.ReadRows(db =>
            {
                return db.Tomatos.Where(m => m.Date.Year == year && m.Date.Month == month).OrderBy(m => m.Date).ToList();
            });
        }
        #endregion

        #region 提醒弹窗

        #region 工作提醒
        //工作提醒
        private void WorkDialog()
        {

            //通知弹窗
            worktoast = new Project1UIToast();
            worktoast.SetIcon("pack://application:,,,/ProjectEye;component/Resources/tomato.ico");
            var start = (string)Application.Current.Resources["Lang_TomatoStart"];
            worktoast.OnButtonClick += (name, toast) => HandleWorkChoice(toast, name == start);
            worktoast.OnAutoHide += Worktoast_OnAutoHide;
            worktoast.Alert($"{Application.Current.Resources["Lang_TomatoTimer"]}", $"{Application.Current.Resources["Lang_TomatoWorkfinishTip3"]}", $"{config.options.Tomato.WorkMinutes} {Application.Current.Resources["Lang_Minutes"]}", 60,
                new string[] {
                    start,
                    $"{Application.Current.Resources["Lang_TomatoEnd"]}"
                });
        }

        private void Worktoast_OnAutoHide(Project1UIToast sender, int type = 0)
        {
            if (sender != worktoast) return;
            worktoast = null;
            Close();
        }

        private void HandleWorkChoice(Project1UIToast sender, bool start)
        {
            if (sender != worktoast) return;
            worktoast = null;
            if (start)
            {
                refreshTick = 1;
                phaseDuration = workTimer.Interval;
                workTimer.Start();
                timerWatcher.Restart();
                tray.UpdateIcon("red-tomato-10");
                icorefreshTimer.Interval = new TimeSpan(0, 0, config.options.Tomato.WorkMinutes * 60 / 10);
                icorefreshTimer.Start();
            }
            else
            {
                Close();
            }
            sender.Hide();
        }


        #endregion

        private void Dialog(string title, string content, string subtitle = "")
        {
            //播放提示音
            if (config.options.Tomato.IsWorkEndSound)
            {
                sound.Play(Enums.SoundType.TomatoWorkEndSound);
            }
            //通知弹窗
            var toast = restToast = new Project1UIToast();
            toast.Closed += (sender, args) =>
            {
                if (restToast == toast) restToast = null;
            };

            toast.SetIcon("pack://application:,,,/ProjectEye;component/Resources/tomato.ico");
            toast.OnButtonClick += Toast_OnButtonClick;
            toast.Alert(title, content, subtitle, 30,
                new string[] {
                    $"{Application.Current.Resources["Lang_Yes"]}",
                });
        }

        private void Toast_OnButtonClick(string name, Project1UIToast sender)
        {
            sender.Hide();
        }

        #endregion


        #endregion
    }
}
