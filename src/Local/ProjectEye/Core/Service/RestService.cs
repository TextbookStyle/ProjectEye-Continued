using System;
using System.Windows.Threading;

namespace ProjectEye.Core.Service
{
    public class RestService : IService
    {
        /// <summary>
        /// 计时器
        /// </summary>
        private readonly DispatcherTimer timer;

        private int timed;
        private int duration;

        /// <summary>
        /// 倒计时更改时发生
        /// </summary>
        public event RestEventHandler TimeChanged;
        /// <summary>
        /// 休息结束时发生
        /// </summary>
        public event RestEventHandler RestCompleted;
        /// <summary>
        /// 进入休息状态时发生
        /// </summary>
        public event RestEventHandler RestStart;
        private readonly ConfigService config;
        public RestService(ConfigService config)
        {
            this.config = config;
            //初始化计时器
            timer = new DispatcherTimer();
            timer.Tick += new EventHandler(timer_Tick);
            timer.Interval = new TimeSpan(0, 0, 1);

        }



        public void Init()
        {
        }
        /// <summary>
        /// 开始休息
        /// </summary>
        public void Start()
        {
            timed = duration = config.options.General.RestTime;
            timer.Start();
            RestStart?.Invoke(this, timed);
        }
        internal void Cancel()
        {
            timer.Stop();
        }

        private void timer_Tick(object sender, EventArgs e)
        {
            if (timed <= 1)
            {
                timer.Stop();
                RestCompleted?.Invoke(this, duration);
            }
            else
            {
                timed--;
                OnTimeChanged();
            }
        }
        private void OnTimeChanged()
        {
            TimeChanged?.Invoke(this, timed);
        }
    }
}
