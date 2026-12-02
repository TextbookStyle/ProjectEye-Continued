using ProjectEye.Core;
using ProjectEye.Core.Models.Options;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using ProjectEye.Models.UI;
using ProjectEye.Views;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

namespace ProjectEye.ViewModels
{
    public sealed class ReminderPreview : UINotifyPropertyChanged, IDisposable
    {
        public sealed class Display
        {
            public Screen Screen { get; set; }
            public string Label { get; set; }
        }

        private readonly ThemeService theme;
        private readonly ScreenService screens;
        private readonly Models.OptionsModel options;
        private readonly Dictionary<Tuple<string, string>, string> drafts =
            new Dictionary<Tuple<string, string>, string>();
        private readonly Dictionary<string, ResourceDictionary> palettes =
            new Dictionary<string, ResourceDictionary>();
        private readonly TipModel state = new TipModel();
        private Display selectedDisplay;
        private ThemeModel selectedTheme;
        private UIDesignModel layout;
        private string originalText;
        private bool updatingDisplays;

        public ReminderPreview(ThemeService theme, ScreenService screens, Models.OptionsModel options)
        {
            this.theme = theme;
            this.screens = screens;
            this.options = options;
            selectedTheme = options.Themes.FirstOrDefault(item => item.ThemeName == options.Data.Style.Theme.ThemeName)
                ?? options.Themes.FirstOrDefault();
            screens.DisplaysChanged += ScreensChanged;
        }

        public IList<Display> Displays { get; private set; }
        public IList<ThemeModel> Themes => options.Themes;
        public Grid Content { get; private set; }
        public bool CanEditText => layout?.FindReminderText() != null;
        public bool HasDraft => SelectedDisplay != null && SelectedTheme != null && drafts.ContainsKey(Selection);
        public bool CanOpenDesigner => SelectedDisplay != null;
        internal event Action TextEdited;
        internal bool HasPendingChanges => drafts.Count > 0;

        public Display SelectedDisplay
        {
            get { return selectedDisplay; }
            set
            {
                if (updatingDisplays || selectedDisplay == value) return;
                selectedDisplay = value;
                OnPropertyChanged(nameof(SelectedDisplay));
                LoadLayout();
            }
        }

        public ThemeModel SelectedTheme
        {
            get { return selectedTheme; }
            set
            {
                if (value == null || selectedTheme == value) return;
                selectedTheme = value;
                OnPropertyChanged(nameof(SelectedTheme));
                OnPropertyChanged(nameof(SelectedThemeName));
                LoadLayout();
            }
        }

        public string SelectedThemeName
        {
            get { return SelectedTheme?.ThemeName; }
            set { SelectedTheme = Themes.FirstOrDefault(item => item.ThemeName == value); }
        }

        public int PreviewStateIndex
        {
            get { return IsCountdown ? 1 : 0; }
            set
            {
                if (value == 0 || value == 1) IsCountdown = value == 1;
            }
        }

        public bool IsCountdown
        {
            get { return state.CountDownVisibility == Visibility.Visible; }
            set
            {
                if (IsCountdown == value) return;
                state.CountDownVisibility = value ? Visibility.Visible : Visibility.Hidden;
                state.TakeButtonVisibility = value ? Visibility.Hidden : Visibility.Visible;
                OnPropertyChanged(nameof(IsCountdown));
                OnPropertyChanged(nameof(PreviewStateIndex));
            }
        }

        public string Text
        {
            get { return TipLayoutRenderer.LocalizeReminderText(layout?.FindReminderText()?.Text); }
            set
            {
                var element = layout?.FindReminderText();
                if (element == null || Text == value) return;
                if (TipLayoutRenderer.HasCountdown(value))
                {
                    throw new ArgumentException((string)Application.Current.Resources["Lang_SettingsCountdownReserved"]);
                }
                element.Text = value;
                if (value == TipLayoutRenderer.LocalizeReminderText(originalText))
                {
                    element.Text = originalText;
                    drafts.Remove(Selection);
                }
                else
                {
                    drafts[Selection] = value;
                }
                Render();
                NotifyDraft();
                TextEdited?.Invoke();
            }
        }

        private Tuple<string, string> Selection => Tuple.Create(SelectedTheme.ThemeName, SelectedDisplay.Screen.DeviceName);

        public void Refresh()
        {
            string previous = SelectedDisplay?.Screen.DeviceName;
            var primaryLabel = Application.Current.Resources["Lang_SettingsPrimaryDisplay"];
            var displayLabel = (string)Application.Current.Resources["Lang_SettingsDisplayLabel"];
            var connected = Screen.AllScreens.OrderByDescending(screen => screen.Primary)
                .ThenBy(screen => screen.DeviceName)
                .Select(screen => new Display
                {
                    Screen = screen,
                    Label = string.Format(displayLabel, screen.DeviceName.Replace(@"\\.\", ""), screen.Bounds.Width,
                        screen.Bounds.Height, screen.Primary ? primaryLabel : string.Empty)
                }).ToList();
            if (Displays == null || !Displays.Select(item => item.Label).SequenceEqual(connected.Select(item => item.Label)))
            {
                updatingDisplays = true;
                Displays = connected;
                selectedDisplay = Displays.FirstOrDefault(item => item.Screen.DeviceName == previous) ?? Displays.FirstOrDefault();
                OnPropertyChanged(nameof(Displays));
                updatingDisplays = false;
                OnPropertyChanged(nameof(SelectedDisplay));
            }
            else
            {
                for (int i = 0; i < connected.Count; i++)
                {
                    Displays[i].Screen = connected[i].Screen;
                }
                if (SelectedDisplay == null) SelectedDisplay = Displays.FirstOrDefault();
            }
            LoadLayout();
        }

        internal void RefreshThemes()
        {
            string current = selectedTheme?.ThemeName;
            selectedTheme = Themes.FirstOrDefault(item => item.ThemeName == current) ?? Themes.FirstOrDefault();
            OnPropertyChanged(nameof(Themes));
            OnPropertyChanged(nameof(SelectedTheme));
            OnPropertyChanged(nameof(SelectedThemeName));
        }

        internal bool SaveChanges()
        {
            bool saved = false;
            try
            {
                foreach (var draft in drafts.ToArray())
                {
                    theme.SaveReminderText(draft.Key.Item1, draft.Key.Item2, draft.Value);
                    drafts.Remove(draft.Key);
                    saved = true;
                }
            }
            finally
            {
                if (saved) LoadLayout();
            }
            return saved;
        }

        private void LoadLayout()
        {
            layout = SelectedDisplay != null && SelectedTheme != null
                ? theme.LoadTipWindowUI(SelectedTheme.ThemeName, SelectedDisplay.Screen.DeviceName) : null;
            var element = layout?.FindReminderText();
            originalText = element?.Text;
            if (element != null && drafts.TryGetValue(Selection, out string draft)) element.Text = draft;

            var now = DateTime.Now;
            state.T = options.Data.General.WarnTime.ToString();
            state.COUNTDOWN = options.Data.General.RestTime;
            state.TIME = now.ToString("HH:mm");
            state.Y = now.ToString("yyyy");
            state.M = now.ToString("MM");
            state.D = now.ToString("dd");
            state.H = now.ToString("HH");
            state.MINUTES = now.ToString("mm");
            state.TWT = "60";
            state.TRT = "2";
            state.TSC = "0";
            Render();
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(CanEditText));
            NotifyDraft();
        }

        internal ResourceDictionary GetPalette(string name)
        {
            if (!palettes.TryGetValue(name, out ResourceDictionary palette))
            {
                palette = new ResourceDictionary();
                foreach (string file in new[] { "Config", "Button" })
                {
                    palette.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri($"/ProjectEye;component/Resources/Themes/{name}/{file}.xaml", UriKind.Relative)
                    });
                }
                palettes.Add(name, palette);
            }
            return palette;
        }

        private void Render()
        {
            Content = null;
            if (layout != null)
            {
                var size = WindowManager.GetSize(SelectedDisplay.Screen);
                Content = TipLayoutRenderer.Create(layout, state, previewTheme: GetPalette(SelectedTheme.ThemeName));
                Content.Width = size.Width;
                Content.Height = size.Height;
            }
            OnPropertyChanged(nameof(Content));
        }

        private void NotifyDraft()
        {
            OnPropertyChanged(nameof(HasDraft));
            OnPropertyChanged(nameof(CanOpenDesigner));
        }

        internal Window CreateTrialWindow(Action<ReminderPracticeState> report)
        {
            if (layout == null) return null;
            var screen = SelectedDisplay.Screen;
            var window = new Window
            {
                Name = "FullscreenReminderPreview", Title = SettingsWindowSession.Text("QuickStartPractice"),
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Topmost = true, Background = Brushes.Black
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
            void Finish(ReminderPracticeState outcome)
            {
                report(outcome);
                window.Close();
            }
            void BeginRest()
            {
                state.COUNTDOWN = 3;
                state.CountDownVisibility = Visibility.Visible;
                state.TakeButtonVisibility = Visibility.Hidden;
                timer.Stop();
                timer.Interval = TimeSpan.FromSeconds(1);
                timer.Start();
            }

            var panel = TipLayoutRenderer.Create(layout, state,
                rest: new Command(_ => BeginRest()),
                skip: new Command(_ => Finish(ReminderPracticeState.Skipped)),
                previewTheme: GetPalette(SelectedTheme.ThemeName));
            var close = new Button
            {
                Content = SettingsWindowSession.Text("WelcomeClosePreview"), Padding = new Thickness(12, 6, 12, 6),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(16)
            };
            close.Click += (sender, args) => Finish(ReminderPracticeState.Skipped);
            panel.Children.Add(close);
            window.Content = panel;
            window.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Escape) return;
                args.Handled = true;
                Finish(ReminderPracticeState.Skipped);
            };
            timer.Tick += (sender, args) =>
            {
                if (state.CountDownVisibility != Visibility.Visible) Finish(ReminderPracticeState.Expired);
                else if (--state.COUNTDOWN <= 0) Finish(ReminderPracticeState.Completed);
            };
            window.Closed += (sender, args) => timer.Stop();
            WindowManager.SetScreenBounds(window, screen);
            window.SourceInitialized += (sender, args) => WindowManager.SetScreenBounds(window, screen);
            timer.Start();
            return window;
        }

        internal static BitmapSource Capture(FrameworkElement content, bool focusReminder = false)
        {
            if (content == null || content.Width <= 0 || content.Height <= 0) return null;
            var size = new Size(content.Width, content.Height);
            content.Measure(size);
            content.Arrange(new Rect(size));
            var frame = new Rect(size);
            var viewport = focusReminder && content is Grid grid ? ReminderViewport(grid, frame) : frame;
            double scale = Math.Min(1, 900 / viewport.Width);
            int width = Math.Max(1, (int)Math.Round(viewport.Width * scale));
            int height = Math.Max(1, (int)Math.Round(viewport.Height * scale));
            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            if (viewport == frame)
            {
                bitmap.Render(content);
            }
            else
            {
                var crop = new DrawingVisual();
                using (var context = crop.RenderOpen())
                {
                    var brush = new VisualBrush(content)
                    {
                        ViewboxUnits = BrushMappingMode.Absolute, Viewbox = viewport,
                        Stretch = Stretch.Fill, AutoLayoutContent = false
                    };
                    context.DrawRectangle(brush, null, new Rect(viewport.Size));
                }
                bitmap.Render(crop);
            }
            return bitmap;
        }

        private static Rect ReminderViewport(Grid content, Rect frame)
        {
            var bounds = Rect.Empty;
            // The renderer puts the desktop background before the reminder content.
            foreach (FrameworkElement child in content.Children.Cast<FrameworkElement>().Skip(1))
            {
                if (child.Visibility != Visibility.Visible || child.Opacity == 0) continue;
                var region = child.TransformToAncestor(content).TransformBounds(new Rect(child.RenderSize));
                region.Intersect(frame);
                if (region.IsEmpty || (region.Width >= frame.Width * 0.9 && region.Height >= frame.Height * 0.9)) continue;
                bounds.Union(region);
            }
            if (bounds.IsEmpty) return frame;

            double width = Math.Min(frame.Width, Math.Max(bounds.Width * 1.24, frame.Width * 0.5));
            double height = Math.Min(frame.Height, Math.Max(bounds.Height * 1.24, frame.Height * 0.5));
            double x = Math.Max(0, Math.Min(frame.Width - width, bounds.X + (bounds.Width - width) / 2));
            double y = Math.Max(0, Math.Min(frame.Height - height, bounds.Y + (bounds.Height - height) / 2));
            return new Rect(x, y, width, height);
        }

        private void ScreensChanged(object sender, EventArgs args)
        {
            if (Displays != null) Refresh();
        }

        public void Dispose()
        {
            screens.DisplaysChanged -= ScreensChanged;
        }
    }
}
