using Microsoft.Win32;
using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ProjectEye.Core.Service
{
    public class ScreenService : IService
    {
        private const int WmDisplayChange = 0x007E;
        private const int WmDpiChanged = 0x02E0;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private HwndSource source;
        private bool disposed;

        public event EventHandler DisplaysChanged;

        public ScreenService()
        {
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += (sender, args) =>
            {
                timer.Stop();
                DisplaysChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        public void Init()
        {
            var hookWindow = new Window
            {
                Width = 0,
                Height = 0,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStyle = WindowStyle.None,
                Visibility = Visibility.Hidden
            };
            hookWindow.SourceInitialized += (sender, args) =>
            {
                source = HwndSource.FromHwnd(new WindowInteropHelper(hookWindow).Handle);
                source.AddHook(WindowMessage);
            };
            hookWindow.Show();
            SystemEvents.DisplaySettingsChanged += SystemDisplaySettingsChanged;
        }

        public void Dispose()
        {
            disposed = true;
            timer.Stop();
            SystemEvents.DisplaySettingsChanged -= SystemDisplaySettingsChanged;
            if (source != null && !source.IsDisposed)
            {
                source.RemoveHook(WindowMessage);
                source.Dispose();
            }
        }

        private void SystemDisplaySettingsChanged(object sender, EventArgs args)
        {
            dispatcher.BeginInvoke(new Action(QueueRefresh));
        }

        private void QueueRefresh()
        {
            if (!disposed)
            {
                timer.Stop();
                timer.Start();
            }
        }

        private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == WmDisplayChange || message == WmDpiChanged)
            {
                QueueRefresh();
            }
            return IntPtr.Zero;
        }
    }
}
