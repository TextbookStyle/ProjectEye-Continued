using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace ProjectEye.Core.Service
{
    /// <summary>
    /// 管理整个程序的后台工作任务
    /// </summary>
    public class BackgroundWorkerService : IService
    {
        /// <summary>
        /// 获取当前是否正在执行后台任务
        /// </summary>
        public bool IsBusy
        {
            get
            {
                lock (actions)
                {
                    return isBusy;
                }
            }
        }
        public delegate void EventHandler();
        public event EventHandler OnCompleted, DoWork;

        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Queue<Action> actions = new Queue<Action>();
        private bool isBusy;
        private volatile bool isShuttingDown;

        public void Init()
        {
            DoWork?.Invoke();
        }

        public void Enqueue(Action action)
        {
            lock (actions)
            {
                actions.Enqueue(action);
                if (isBusy)
                {
                    return;
                }
                isBusy = true;
            }

            try
            {
                if (!isShuttingDown && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
                {
                    if (dispatcher.CheckAccess())
                    {
                        DoWork?.Invoke();
                    }
                    else
                    {
                        dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!isShuttingDown && IsBusy)
                            {
                                DoWork?.Invoke();
                            }
                        }));
                    }
                }
            }
            finally
            {
                Task.Run((Action)ProcessQueue);
            }
        }

        private void ProcessQueue()
        {
            while (true)
            {
                Action action;
                lock (actions)
                {
                    if (actions.Count == 0)
                    {
                        isBusy = false;
                        Monitor.PulseAll(actions);
                        break;
                    }
                    action = actions.Dequeue();
                }

                try
                {
                    action();
                }
                catch (Exception error)
                {
                    LogHelper.Error(error.ToString());
                }
            }

            if (!isShuttingDown && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!isShuttingDown && !IsBusy)
                    {
                        OnCompleted?.Invoke();
                    }
                }));
            }
        }

        public void BeginShutdown()
        {
            isShuttingDown = true;
        }

        public bool WaitForIdle(TimeSpan timeout)
        {
            var elapsed = Stopwatch.StartNew();
            lock (actions)
            {
                while (isBusy)
                {
                    var remaining = timeout - elapsed.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                    {
                        return false;
                    }
                    Monitor.Wait(actions, remaining);
                }
                return true;
            }
        }
    }
}
