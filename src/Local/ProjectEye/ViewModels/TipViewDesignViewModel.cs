using Project1.UI.Controls;
using ProjectEye.Core;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using ProjectEye.Models.UI;
using ProjectEye.Views;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace ProjectEye.ViewModels
{
    public class TipViewDesignViewModel : TipViewDesignModel, IViewModel, IDisposable
    {
        private string lastSavedText;
        public string ScreenName { get; set; }
        public string EditingTheme { get; private set; }
        public string EditingScope { get; private set; }
        public Window WindowInstance { get; set; }

        private readonly ConfigService config;
        private readonly ThemeService theme;
        private readonly MainService main;

        public event ViewModelEventHandler ChangedEvent;
        internal event Action LayoutSaved;

        public Command commonCommand { get; set; }
        public Command saveCommand { get; set; }
        public Command restoreCommand { get; set; }


        public string TipText { get; set; }
        public TipViewDesignViewModel(
            ConfigService config,
            ThemeService theme,
            MainService main)
        {

            this.config = config;
            this.theme = theme;
            this.main = main;

            TipText = config.options.Style.TipContent;
            commonCommand = new Command(new Action<object>(commonCommand_action));
            saveCommand = new Command(_ => Save());
            restoreCommand = new Command(_ => RestoreDefaults());
            PropertyChanged += (sender, args) =>
            {
                if (args.PropertyName == nameof(Container)) LoadCurrentLayout();
            };
        }

        internal void Edit(string themeName, string themeLabel, string displayLabel)
        {
            EditingTheme = themeName;
            EditingScope = string.Format(Text("LayoutEditingScope"), displayLabel, themeLabel);
            OnPropertyChanged(nameof(EditingScope));
            LoadCurrentLayout();
        }

        private void LoadCurrentLayout()
        {
            if (Container == null || EditingTheme == null) return;
            try
            {
                var layout = theme.LoadTipWindowUI(EditingTheme, ScreenName);
                lastSavedText = layout.FindReminderText()?.Text;
                ApplyLayout(layout);
            }
            catch (Exception error) when (IsLayoutError(error))
            {
                LogHelper.Warning(error.ToString());
                Modal(Text("LayoutLoadFailed"));
            }
        }

        private void ApplyLayout(UIDesignModel layout)
        {
            Container.SetContainerAttr(layout.ContainerAttr);
            Container.ReplaceElements(layout.Elements);
        }

        private void RestoreDefaults()
        {
            if (Container == null || EditingTheme == null) return;
            try
            {
                var layout = theme.CreateDefaultTipWindowUI(EditingTheme, ScreenName);
                string reminderText = CaptureLayout().FindReminderText()?.Text ?? lastSavedText;
                if (reminderText != null) layout.FindReminderText().Text = reminderText;
                ApplyLayout(layout);
                Modal(Text("LayoutDefaultsDraft"));
            }
            catch (Exception error) when (IsLayoutError(error))
            {
                LogHelper.Warning(error.ToString());
                Modal(Text("LayoutLoadFailed"));
            }
        }

        private UIDesignModel CaptureLayout()
        {
            return new UIDesignModel
            {
                LayoutWidth = Container.ActualWidth,
                LayoutHeight = Container.ActualHeight,
                ContainerAttr = Container.GetContainerAttr(),
                Elements = Container.GetElements()
            };
        }

        private void Save()
        {
            if (Container == null || EditingTheme == null) return;
            try
            {
                var layout = CaptureLayout();
                var reminderText = layout.FindReminderText();
                string draftText = reminderText?.Text;
                if (reminderText != null && draftText == lastSavedText)
                {
                    // The settings page can save the reminder text while this layout is open.
                    var latestText = theme.LoadTipWindowUI(EditingTheme, ScreenName).FindReminderText();
                    if (latestText != null) reminderText.Text = latestText.Text;
                }

                string missingAction = MissingRequiredAction(layout);
                if (missingAction != null)
                {
                    Modal(string.Format(Text("LayoutRequiredAction"), missingAction));
                    return;
                }

                theme.SaveTipWindowUI(EditingTheme, ScreenName, layout);
                lastSavedText = reminderText?.Text;
                if (lastSavedText != draftText) ApplyLayout(layout);
            }
            catch (Exception error) when (IsLayoutError(error))
            {
                LogHelper.Warning(error.ToString());
                Modal(Text("LayoutSaveFailed"));
                return;
            }

            main.CreateTipWindows();
            LayoutSaved?.Invoke();
            Modal(Text("LayoutSaved"));
        }

        private string MissingRequiredAction(UIDesignModel layout)
        {
            var style = config.options.Style;
            var behavior = config.options.Behavior;
            if (!style.IsTipAsk || behavior.UseCompactReminder || behavior.IsDisabledSkip) return null;

            var rest = new Command(_ => { });
            var skip = new Command(_ => { });
            var state = new TipModel { TakeButtonVisibility = Visibility.Visible, CountDownVisibility = Visibility.Hidden };
            var rendered = TipLayoutRenderer.Create(layout, state, WindowInstance, rest, skip);
            var size = new Size(layout.LayoutWidth, layout.LayoutHeight);
            rendered.Measure(size);
            rendered.Arrange(new Rect(size));

            bool IsReachable(Command command)
            {
                foreach (var button in rendered.Children.OfType<Project1UIButton>().Where(item => item.Command == command))
                {
                    if (!button.IsEnabled || button.Opacity <= 0 || button.ActualWidth <= 0 || button.ActualHeight <= 0)
                        continue;
                    var center = button.TransformToVisual(rendered).Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                    if (center.X < 0 || center.Y < 0 || center.X >= size.Width || center.Y >= size.Height)
                        continue;
                    // This validation surface is measured off-screen, so use its visual hit-test result.
                    var hit = VisualTreeHelper.HitTest(rendered, center)?.VisualHit;
                    for (var node = hit; node != null; node = VisualTreeHelper.GetParent(node))
                    {
                        if (node == button) return true;
                    }
                }
                return false;
            }

            if (!IsReachable(rest)) return Text("DefaultBreakStart");
            return IsReachable(skip) ? null : Text("DefaultBreakSkip");
        }

        private static string Text(string key) => (string)Application.Current.Resources["Lang_" + key];

        private static bool IsLayoutError(Exception error) =>
            error is IOException || error is UnauthorizedAccessException ||
            error is InvalidOperationException || error is ArgumentException || error is Newtonsoft.Json.JsonException;

        private void commonCommand_action(object obj)
        {
            switch (obj.ToString())
            {
                case "quit":
                    WindowManager.Close("TipViewDesignWindow");
                    break;

            }
        }

        private void Modal(string msg)
        {
            ModalText = msg;
            ShowModal = true;
        }
        public void OnChanged()
        {
            ChangedEvent?.Invoke();
        }

        #region IDisposable Support
        private bool disposedValue = false; // 要检测冗余调用

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: 释放托管状态(托管对象)。
                }

                // TODO: 释放未托管的资源(未托管的对象)并在以下内容中替代终结器。
                // TODO: 将大型字段设置为 null。
                LayoutSaved = null;
                ScreenName = null;
                WindowInstance = null;
                ChangedEvent = null;
                commonCommand = null;
                saveCommand = null;
                restoreCommand = null;
                TipText = null;
                disposedValue = true;
                Debug.WriteLine("Dispose!");
            }
        }

        // TODO: 仅当以上 Dispose(bool disposing) 拥有用于释放未托管资源的代码时才替代终结器。
        ~TipViewDesignViewModel()
        {
            // 请勿更改此代码。将清理代码放入以上 Dispose(bool disposing) 中。
            Dispose(false);
        }

        // 添加此代码以正确实现可处置模式。
        public void Dispose()
        {
            // 请勿更改此代码。将清理代码放入以上 Dispose(bool disposing) 中。
            Dispose(true);
            // TODO: 如果在以上内容中替代了终结器，则取消注释以下行。
            GC.SuppressFinalize(this);
        }
        #endregion
    }
}
