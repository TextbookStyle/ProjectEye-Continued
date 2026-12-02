using ProjectEye.Core.Models;
using ProjectEye.Core.Service;
using ProjectEye.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Screen = System.Windows.Forms.Screen;
using System.Windows;

namespace ProjectEye.Core
{
    /// <summary>
    /// 窗口管理
    /// </summary>
    public class WindowManager
    {
        private static IList<WindowModel> windowList;
        private static IList<object> viewModelList;
        public static ServiceCollection serviceCollection { get; set; }
        static WindowManager()
        {
            windowList = new List<WindowModel>();
            viewModelList = new List<object>();

        }

        //window
        #region 创建窗口
        private static Window CreateWindow(string name, Screen screen, bool fullscreen, bool newViewModel)
        {
            var viewModel = GetCreateViewModel(name, newViewModel);
            var type = Type.GetType("ProjectEye.Views." + name);
            var window = (Window)Activator.CreateInstance(type);
            window.Uid = name;
            window.DataContext = viewModel;
            window.Closed += window_closed;

            if (fullscreen)
            {
                SetScreenBounds(window, screen);
                window.SourceInitialized += (sender, args) =>
                {
                    var current = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == screen.DeviceName);
                    SetNativeBounds(window, (current ?? screen).Bounds);
                };
            }

            windowList.Add(new WindowModel { window = window, screen = screen.DeviceName });
            if (viewModel is IViewModel basicModel)
            {
                basicModel.ScreenName = screen.DeviceName.Replace("\\", "");
                basicModel.WindowInstance = window;
                basicModel.OnChanged();
            }
            return window;
        }

        public static Window CreateWindowInScreen(string name, Screen screen = null, bool isMaximized = false, bool newViewModel = false)
        {
            return CreateWindow(name, screen ?? Screen.PrimaryScreen, isMaximized, newViewModel);
        }

        public static Window[] CreateWindow(string name, bool isMaximized, bool newViewModel = false)
        {
            return Screen.AllScreens
                .Select(screen => CreateWindow(name, screen, isMaximized, newViewModel)).ToArray();
        }
        #endregion

        #region 获取窗口
        /// <summary>
        /// 通过窗口类名获取已经创建的窗口实例
        /// </summary>
        /// <param name="name">窗口类名</param>
        /// <returns>成功返回窗口实例数组，失败返回NULL</returns>
        public static Window[] GetWindows(string name)
        {
            var window = windowList.Where(m => m.window.Uid == name).Select(s => s.window);
            if (window.Count() > 0)
            {
                return window.ToArray();
            }
            return null;
        }
        /// <summary>
        /// 获取window通过窗口类名+显示器（驱动名称）查找
        /// </summary>
        /// <param name="windowName"></param>
        /// <param name="screen"></param>
        /// <returns>成功只会返回window实例</returns>
        public static Window GetWindowByScreen(string windowName, string screen)
        {
            var select = windowList.Where(m => m.window.Uid == windowName
              && m.screen == screen).Select(s => s.window);
            if (select.Count() == 1)
            {
                return select.Single();
            }
            return null;
        }
        /// <summary>
        /// 获取windowmodel
        /// </summary>
        /// <param name="windowName">窗口类名</param>
        /// <param name="screen">显示器</param>
        /// <returns></returns>
        public static WindowModel GetWindowModel(string windowName, string screen)
        {
            var select = windowList.Where(m => m.window.Uid == windowName
              && m.screen == screen);
            if (select.Count() > 0)
            {
                return select.Single();
            }
            return null;
        }
        #endregion

        #region 显示窗口
        public static void Show(string name)
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            foreach (var screen in screens)
            {
                var window = GetWindowByScreen(name, screen.DeviceName) as Project1.UI.Controls.Project1UIWindow;
                if (window != null)
                {
                    window.WShow();
                }
            }
        }
        #endregion

        #region 关闭窗口
        /// <summary>
        /// 关闭窗口（所有显示器）
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public static int Close(string name)
        {
            var windows = GetWindows(name);
            if (windows == null)
            {
                return 0;
            }

            RemoveWindow(name);
            foreach (var window in windows)
            {
                window.Closed -= window_closed;
                window.Close();
            }
            RemoveViewModel(name);
            return windows.Length;
        }
        #endregion

        #region 隐藏窗口
        public static int Hide(string name, bool immediately = false)
        {
            var windows = GetWindows(name);
            if (windows == null)
            {
                return 0;
            }

            foreach (var window in windows)
            {
                if (!window.IsVisible) continue;
                var tip = (Project1.UI.Controls.Project1UIWindow)window;
                if (immediately || !tip.IsAnimation || tip.WindowAnimationType == Project1.UI.Controls.Project1UIWindow.AnimationType.None)
                {
                    tip.Hide();
                }
                else
                {
                    tip.WHide();
                }
            }
            return windows.Length;
        }
        #endregion

        #region 移除窗口实例
        private static void RemoveWindow(string name)
        {
            var select = windowList.Where(m => m.window.Uid == name).ToList();
            foreach (var windowModel in select)
            {
                windowList.Remove(windowModel);
            }
        }
        #endregion

        public static void RefreshTipWindows(bool reminderActive)
        {
            var screens = Screen.AllScreens;
            var current = windowList.Where(model => model.window.Uid == "TipWindow").ToArray();
            var wasVisible = reminderActive && current.Any(model => model.window.IsVisible);
            foreach (var screen in screens)
            {
                var window = GetWindowByScreen("TipWindow", screen.DeviceName);
                if (window == null)
                {
                    var tip = (Project1.UI.Controls.Project1UIWindow)CreateWindowInScreen("TipWindow", screen, true);
                    if (wasVisible)
                    {
                        tip.WShow();
                    }
                }
                else
                {
                    SetScreenBounds(window, screen);
                    ((TipViewModel)window.DataContext).RefreshLayout(window, screen.DeviceName.Replace("\\", ""));
                }
            }

            foreach (var model in current.Where(model => !screens.Any(screen => screen.DeviceName == model.screen)))
            {
                windowList.Remove(model);
                model.window.Closed -= window_closed;
                model.window.Close();
            }

            foreach (var compact in Application.Current.Windows.OfType<Views.CompactTipWindow>())
            {
                compact.Position();
            }
        }

        internal static void PositionCompactReminder(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out var bounds)) return;

            var screen = Screen.PrimaryScreen;
            var dpi = screen.GetDpi(DpiType.Effective);
            var area = screen.WorkingArea;
            int marginX = (int)Math.Ceiling(16 * dpi.x / 96.0);
            int marginY = (int)Math.Ceiling(16 * dpi.y / 96.0);
            int left = Math.Max(area.Left, area.Right - (bounds.Right - bounds.Left) - marginX);
            int top = Math.Max(area.Top, area.Bottom - (bounds.Bottom - bounds.Top) - marginY);
            SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, NoSize | NoZOrder | NoActivate);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowRect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);

        internal static void SetScreenBounds(Window window, Screen screen)
        {
            var bounds = screen.Bounds;
            var size = GetSize(screen);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = bounds.Left * 96.0 / size.XDPI;
            window.Top = bounds.Top * 96.0 / size.YDPI;
            window.Width = size.Width;
            window.Height = size.Height;
            SetNativeBounds(window, bounds);
        }

        private static void SetNativeBounds(Window window, System.Drawing.Rectangle bounds)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
            {
                SetWindowPos(handle, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height, NoZOrder | NoActivate);
            }
        }

        private const uint NoSize = 0x0001;
        private const uint NoZOrder = 0x0004;
        private const uint NoActivate = 0x0010;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        public class Size
        {
            public double Width { get; set; }
            public double Height { get; set; }
            public uint XDPI { get; set; }
            public uint YDPI { get; set; }
        }

        public static Size GetSize(Screen screen)
        {
            var dpi = screen.GetDpi(DpiType.Effective);
            return new Size
            {
                Width = screen.Bounds.Width * 96.0 / dpi.x,
                Height = screen.Bounds.Height * 96.0 / dpi.y,
                XDPI = dpi.x,
                YDPI = dpi.y
            };
        }

        //window event
        #region 窗口被关闭event
        private static void window_closed(object sender, EventArgs e)
        {
            var window = (Window)sender;
            var model = windowList.FirstOrDefault(item => item.window == window);
            if (model != null)
            {
                windowList.Remove(model);
                if (Close(window.Uid) == 0)
                {
                    RemoveViewModel(window.Uid);
                }
            }
        }
        #endregion

        //viewmodel
        #region 创建viewmodel实例
        private static object CreateViewModel(string windowName)
        {
            string nameSpace = "ProjectEye.ViewModels";
            string viewModelName = windowName.Replace("Window", "ViewModel");
            Type type = Type.GetType(nameSpace + "." + viewModelName);
            if (type == null)
            {
                //找不到对应的ViewModel
                return null;
            }
            var constructorInfoObj = type.GetConstructors()[0];
            var constructorParameters = constructorInfoObj.GetParameters();
            int constructorParametersLength = constructorParameters.Length;
            Type[] types = new Type[constructorParametersLength];
            object[] objs = new object[constructorParametersLength];
            for (int i = 0; i < constructorParametersLength; i++)
            {
                string typeFullName = constructorParameters[i].ParameterType.FullName;
                Type t = Type.GetType(typeFullName);
                types[i] = t;

                objs[i] = serviceCollection.GetInstance(typeFullName);

            }
            ConstructorInfo ctor = type.GetConstructor(types);
            object instance = ctor.Invoke(objs);
            viewModelList.Add(instance);
            return instance;
        }
        #endregion

        #region 获取viewmodel实例
        private static List<object> GetViewModel(string windowName)
        {
            string viewModelName = windowName.Replace("Window", "ViewModel");
            var select = viewModelList.Where(m => m.GetType().Name == viewModelName);
            if (select.Count() > 0)
            {
                return select.ToList();
            }
            return null;
        }
        #endregion

        #region 获取viewmodel实例，不存在时创建
        internal static object GetCreateViewModel(string windowName, bool newViewmodel = false)
        {
            var viewModel = GetViewModel(windowName);
            if (viewModel == null || newViewmodel)
            {
                return CreateViewModel(windowName);
            }
            return viewModel[0];
        }
        #endregion

        #region 移除viewmodel实例
        private static void RemoveViewModel(string windowName)
        {
            var viewModel = GetViewModel(windowName);
            if (viewModel != null)
            {
                foreach (var model in viewModel)
                {
                    viewModelList.Remove(model);
                }
            }
        }
        #endregion


    }
}
