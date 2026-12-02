using Project1.UI.Controls;
using Project1.UI.Controls.Models;
using ProjectEye;
using ProjectEye.Core;
using ProjectEye.Core.Net;
using ProjectEye.Core.Models.Options;
using ProjectEye.Core.Service;
using ProjectEye.ViewModels;
using ProjectEye.Views;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

internal static class SettingsSmoke
{
    private static int result = 1;
    private const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    private static int Main(string[] args)
    {
        var app = new App();
        app.OnServiceInitialized += async () =>
        {
            try
            {
                await VerifyWinUiSettings();
                VerifyClassicWelcome();
                VerifyFocusedReminderPreview();
                await VerifyQuickStartPractice();
                await VerifySettings(args.Single());
                await VerifyWorkSchedule();
                await VerifyReminderFeatures();
                VerifyAnimationMigration();
                result = 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            finally
            {
                app.Shutdown(result);
            }
        };
        app.Run();
        return result;
    }

    private static async Task VerifyWinUiSettings()
    {
        var tray = Service<TrayService>();
        Service<ConfigService>().options.General.LeaveListener = false;
        Service<MainService>().Start();
        var host = (IDisposable)tray.GetType().GetField("settingsWindow", InstancePrivate).GetValue(tray);
        string config = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "config.xml");

        Environment.SetEnvironmentVariable("PROJECTEYE_WINUI_SMOKE", "1");
        try
        {
            var onboardingTime = Stopwatch.StartNew();
            var processField = host.GetType().GetField("process", InstancePrivate);
            while (processField.GetValue(host) == null && onboardingTime.Elapsed < TimeSpan.FromSeconds(12))
                await Task.Delay(30);
            Check(processField.GetValue(host) is Process, "fresh startup automatically launches the packaged WinUI welcome");
            var completion = (Task<int>)host.GetType().GetProperty("SmokeCompletion", InstancePrivate).GetValue(host);
            var fullscreen = await WaitForPracticeReminder(completion, window => window.Name == "FullscreenReminderPreview");
            var primaryBounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            var physicalSize = fullscreen == null ? new Vector() :
                PresentationSource.FromVisual(fullscreen).CompositionTarget.TransformToDevice.Transform(
                    new Vector(fullscreen.ActualWidth, fullscreen.ActualHeight));
            Check(fullscreen != null && fullscreen.WindowStyle == WindowStyle.None && fullscreen.Topmost &&
                Math.Abs(physicalSize.X - primaryBounds.Width) <= 2 && Math.Abs(physicalSize.Y - primaryBounds.Height) <= 2,
                "the full-screen preview uses the actual display and a separate topmost window");
            Visuals<Project1UIButton>(fullscreen).Single(button =>
                Equals(button.Content, Application.Current.Resources["Lang_DefaultBreakStart"])).Command.Execute(null);
            var practice = (CompactTipWindow)await WaitForPracticeReminder(completion, window => window is CompactTipWindow);
            Check(practice != null, "the welcome guide can launch the real practice window on request");
            var practiceClosed = new TaskCompletionSource<TimeSpan>();
            practice.Closed += (sender, args) => practiceClosed.TrySetResult(onboardingTime.Elapsed);
            ((Project1UIButton)practice.FindName("RestButton")).Command.Execute(null);
            await VerifyAdvancedLayoutEditor(completion);
            var elapsed = await Task.WhenAny(practiceClosed.Task, Task.Delay(8000)) == practiceClosed.Task
                ? await practiceClosed.Task : TimeSpan.MaxValue;
            Check(elapsed < TimeSpan.FromMinutes(2),
                "the first-run WinUI path completes a practice break (" + elapsed.TotalSeconds.ToString("F1") + " s)");
            bool finished = await Task.WhenAny(completion, Task.Delay(18000)) == completion;
            Check(finished && await completion == 0,
                "WinUI verifies welcome layout at narrow, wide and maximized sizes, both previews, and confirmation");
            Check(Stored(config, "General", "QuickStartCompleted") == "true",
                "WinUI saves welcome dismissal in the original configuration");
            Check(Stored(config, "Behavior", "ResumeTimerAfterUnlock") == "true",
                "the WinUI switch writes through to the original config.xml");
            var configuration = Service<ConfigService>();
            configuration.options.Behavior.ResumeTimerAfterUnlock = false;
            Check(configuration.Save(), "the WinUI smoke test restores the previous setting");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PROJECTEYE_WINUI_SMOKE", null);
            host.Dispose();
        }
    }

    private static async Task<Window> WaitForPracticeReminder(Task<int> smokeCompletion, Func<Window, bool> match)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(18) && !smokeCompletion.IsCompleted)
        {
            var practice = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsVisible && match(window));
            if (practice != null) return practice;
            await Task.Delay(30);
        }
        return null;
    }

    private static void VerifyClassicWelcome()
    {
        var config = Service<ConfigService>();
        bool compact = config.options.Behavior.UseCompactReminder;
        var window = (OptionsWindow)WindowManager.CreateWindowInScreen("OptionsWindow");
        typeof(OptionsWindow).GetMethod("OpenWelcome", InstancePrivate).Invoke(window, new object[] { false });
        var welcome = (Grid)window.FindName("WelcomeView");
        var navigation = (TabControl)window.FindName("Sections");
        var mode = (ComboBox)window.FindName("WelcomeMode");
        var preview = (Image)window.FindName("WelcomePreview");
        Check(welcome.Visibility == Visibility.Visible && navigation.Visibility == Visibility.Collapsed &&
            mode.SelectedIndex == (compact ? 1 : 0) && HasVisiblePreview(preview.Source as BitmapSource),
            "classic settings can reopen the welcome and render the configured reminder preview");
        mode.SelectedIndex = compact ? 0 : 1;
        Check(HasVisiblePreview(preview.Source as BitmapSource) && config.options.Behavior.UseCompactReminder == compact,
            "the second classic welcome preview renders without changing the reminder style");
        var confirm = (Project1UIButton)window.FindName("WelcomeSettings");
        Check(window.FindName("WelcomeSkip") == null &&
            Equals(confirm.Content, Application.Current.Resources["Lang_WelcomeConfirm"]) &&
            ((Project1UIButton)window.FindName("WelcomePractice")).HorizontalAlignment == HorizontalAlignment.Center,
            "classic settings centers Preview and displays a single confirmation button");
        confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, confirm));
        Check(welcome.Visibility == Visibility.Collapsed && navigation.Visibility == Visibility.Visible,
            "one click returns from a reopened classic welcome to settings");
        window.Close();
    }

    private static bool HasVisiblePreview(BitmapSource bitmap)
    {
        if (bitmap == null || bitmap.PixelWidth < 2 || bitmap.PixelHeight < 2) return false;
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        for (int i = 4; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] > 0 && (pixels[i] != pixels[0] || pixels[i + 1] != pixels[1] ||
                pixels[i + 2] != pixels[2] || pixels[i + 3] != pixels[3])) return true;
        }
        return false;
    }

    private static void VerifyFocusedReminderPreview()
    {
        var sample = new Grid { Width = 1600, Height = 900 };
        sample.Children.Add(new Border { Background = Brushes.Black });
        sample.Children.Add(new Border
        {
            Width = 200, Height = 120, Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform(1120, 450)
        });

        var capture = typeof(ReminderPreview).GetMethod("Capture", BindingFlags.Static | BindingFlags.NonPublic);
        var full = (BitmapSource)capture.Invoke(null, new object[] { sample, false });
        var focused = (BitmapSource)capture.Invoke(null, new object[] { sample, true });
        Check(full.PixelWidth == 900 && full.PixelHeight == 506 &&
            focused.PixelWidth == 800 && focused.PixelHeight == 450 && HasVisiblePreview(focused),
            "welcome preview focuses on an off-center reminder while appearance keeps the full desktop");
    }

    private static async Task VerifyQuickStartPractice()
    {
        var config = Service<ConfigService>();
        var main = Service<MainService>();
        var tray = Service<TrayService>();
        var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "config.xml");
        var returning = new ConfigService(Service<SystemResourcesService>());
        returning.Init();
        Check(returning.options.General.QuickStartCompleted,
            "the guide completion is preserved when reloading the config");

        main.Start();
        string state = (string)TrayCall(tray, "GetCurrentReminderText");
        Check(ReminderStateOf(main) == "Counting" &&
            state.Contains((string)Application.Current.Resources["Lang_TrayState_Counting"]),
            "the guide reports the running reminder timer from the same source as the tray");

        var data = Service<StatisticService>().GetTodayData();
        double restTime = data.ResetTime;
        int skips = data.SkipCount;
        string xml = File.ReadAllText(configPath);
        string outcome = ReminderOutcomeOf(main);
        double remaining = main.GetRestCountdownMinutes();
        var elapsed = Stopwatch.StartNew();
        var show = typeof(MainService).GetMethod("TryShowPracticeReminder", InstancePrivate);
        Check((bool)show.Invoke(main, null) && (bool)show.Invoke(main, null),
            "creating a practice reminder again while it is open succeeds without queueing another");
        var practice = Application.Current.Windows.OfType<CompactTipWindow>().Single(window => window.IsVisible);
        var begin = (Project1UIButton)practice.FindName("RestButton");
        begin.Command.Execute(null);
        Check(((TextBlock)practice.FindName("CountdownLabel")).Visibility == Visibility.Visible &&
            ((System.Windows.Documents.Run)practice.FindName("CountdownNumber")).Text == "3",
            "the practice window starts a three-second break through the normal compact surface");
        await Task.Delay(3400);
        Check(((TextBlock)practice.FindName("ReminderMessage")).Text ==
            (string)Application.Current.Resources["Lang_QuickStartCompleted"],
            "the practice break completes with explicit feedback");
        await Task.Delay(2200);
        Check(!practice.IsVisible && elapsed.Elapsed < TimeSpan.FromMinutes(2),
            "the scripted first-use practice closes well within two minutes");
        Check(main.IsWorkTimerRun() && main.GetRestCountdownMinutes() < remaining &&
            ReminderOutcomeOf(main) == outcome && File.ReadAllText(configPath) == xml &&
            data.ResetTime == restTime && data.SkipCount == skips,
            "the practice leaves the real timer, last reminder outcome, saved settings and statistics intact");

        Check((bool)show.Invoke(main, null), "the practice can be opened again after completing it");
        practice = Application.Current.Windows.OfType<CompactTipWindow>().Single(window => window.IsVisible);
        ((Project1UIButton)practice.FindName("SkipButton")).Command.Execute(null);
        Check(((TextBlock)practice.FindName("ReminderMessage")).Text ==
            (string)Application.Current.Resources["Lang_QuickStartSkipped"] &&
            ReminderOutcomeOf(main) == outcome && data.SkipCount == skips,
            "skipping the practice completes it without recording a real skip");
        await Task.Delay(2300);
        var practiceState = typeof(MainService).GetProperty("PracticeState", InstancePrivate);
        Check(practiceState.GetValue(main).ToString() == "Skipped", "the guide receives the skipped practice outcome");
        Check((bool)show.Invoke(main, null), "the practice can be reopened after skipping");
        practice = Application.Current.Windows.OfType<CompactTipWindow>().Single(window => window.IsVisible);
        SessionChange(main, SessionSwitchReason.SessionLock);
        Check(!practice.IsVisible && practiceState.GetValue(main).ToString() == "Interrupted" &&
            !(bool)show.Invoke(main, null), "locking interrupts the active practice and prevents it from reopening");
        SessionChange(main, SessionSwitchReason.SessionUnlock);
    }

    private static async Task VerifyAdvancedLayoutEditor(Task<int> settingsCompletion)
    {
        var timeout = Stopwatch.StartNew();
        TipViewDesignViewModel editor = null;
        while (!settingsCompletion.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(12))
        {
            var window = WindowManager.GetWindows("TipViewDesignWindow")?.SingleOrDefault();
            editor = window?.DataContext as TipViewDesignViewModel;
            if (editor?.Container != null && editor.Container.ActualWidth > 0) break;
            await Task.Delay(40);
        }
        Check(editor?.Container != null && editor.EditingScope.Contains(editor.ScreenName.TrimStart('.')) &&
              editor.EditingTheme == "Dark", "advanced layout displays the selected monitor and its preview theme");

        var container = editor.Container;
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UI", editor.EditingTheme + "_" + editor.ScreenName + ".json");
        string previous = File.ReadAllText(path);
        var rest = container.Children.OfType<Project1UIDesignItem>()
            .Single(item => ((DesignItemModel)item.DataContext).Command == "rest");
        container.Children.Remove(rest);
        editor.saveCommand.Execute(null);
        Check(editor.ShowModal && editor.ModalText.Contains((string)Application.Current.Resources["Lang_DefaultBreakStart"]) &&
              File.ReadAllText(path) == previous, "advanced layout rejects a missing rest button without changing the saved layout");

        editor.restoreCommand.Execute(null);
        Check(container.GetElements().Any(item => item.Text == "ProjectEye layout smoke text") &&
              container.GetElements().Any(item => item.Command == "rest") &&
              File.ReadAllText(path) == previous, "restoring the default layout preserves reminder text and stays in the draft");
        editor.ShowModal = false;
        var image = container.Children.OfType<Project1UIDesignItem>()
            .First(item => item.Content is Image);
        ((TranslateTransform)image.RenderTransform).X += 25;
        container.UpdateLayout();
        editor.saveCommand.Execute(null);
        Check(editor.ModalText == (string)Application.Current.Resources["Lang_LayoutSaved"] &&
              File.ReadAllText(path).Contains("ProjectEye layout smoke text"),
              "the advanced layout saves restored controls and custom text (" + editor.ModalText + ")");
        await Task.Delay(600);
        WindowManager.Close("TipViewDesignWindow");
    }

    private static async Task VerifySettings(string version)
    {
        Service<MainService>().Pause();
        var config = Service<ConfigService>();
        var configFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "config.xml");
        var window = WindowManager.CreateWindowInScreen("OptionsWindow");
        window.Show();
        window.UpdateLayout();
        var model = (OptionsViewModel)window.DataContext;
        var tabs = Visuals<TabControl>(window).Single(tab => tab.Name == "Sections");
        tabs.SelectedIndex = 0;
        window.UpdateLayout();

        Check(model.Model.Version == version && model.Model.VersionLink.EndsWith("/" + version),
            "About page version and tag link match the release");
        var update = new GithubRelease("", version);
        update.Info.DownloadUrl = "https://example.invalid/ProjectEye.zip";
        update.Info.Version = "1.0.0";
        Check(!update.IsCanUpdate(), "update checker rejects a downgrade");
        update.Info.Version = version;
        Check(!update.IsCanUpdate(), "update checker ignores the current version");
        if (version.EndsWith("-dev"))
        {
            update.Info.Version = version.Replace("-dev", "-alpha");
            Check(update.IsCanUpdate(), "update checker recognizes alpha after dev");
            update.Info.Version = version.Replace("-dev", "-beta");
            Check(update.IsCanUpdate(), "update checker recognizes beta after dev");
            update.Info.Version = version.Split('-')[0];
            Check(update.IsCanUpdate(), "update checker recognizes stable release after dev");
        }
        if (version.EndsWith("-alpha"))
        {
            update.Info.Version = version.Replace("-alpha", "-beta");
            Check(update.IsCanUpdate(), "update checker recognizes beta after alpha");
            update.Info.Version = version.Split('-')[0];
            Check(update.IsCanUpdate(), "update checker recognizes stable release after alpha");
        }

        Check(Visuals<Project1UIButton>(window).All(button =>
            !Equals(button.Content, Application.Current.Resources["Lang_Apply"])), "no Apply button");
        var selected = Visuals<TabItem>(tabs).Single(item => item.IsSelected);
        var border = (Border)selected.Template.FindName("Surface", selected);
        var bounds = border.TransformToAncestor(tabs).TransformBounds(new Rect(border.RenderSize));
        Check(bounds.Width > 100 && bounds.Height >= 42 && bounds.Bottom < tabs.ActualHeight,
            "selected navigation border is fully arranged (" + bounds + ")");

        Check(config.options.Style.Language.Value == "zh" && model.Model.SelectedLanguage.Value == "zh",
            "the language list order does not change the default language");
        var configDefaults = config.options.Behavior;
        Check(!configDefaults.UseCompactReminder && !configDefaults.ResumeTimerAfterUnlock &&
            configDefaults.ReminderWaitSeconds == 30, "existing reminder settings have compatible defaults");
        Named<CheckBox>(window, "Lang_SettingsResumeTimer").SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Named<CheckBox>(window, "Lang_SettingsCompactReminder").SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        var wait = Named<TimeWheel>(window, "Lang_SettingsReminderWait");
        Check(wait.IsDuration && wait.UsesSeconds && ((FrameworkElement)wait.FindName("MajorColumn")).Visibility == Visibility.Collapsed,
            "timeouts use a single seconds wheel");
        wait.SetCurrentValue(TimeWheel.ValueProperty, 1);
        TurnWheel(wait, "MinorPrevious");
        Check(wait.Value == 300, "seconds wheel wraps across the full allowed range");
        TurnWheel(wait, "MinorNext");
        Check(wait.Value == 1, "seconds wheel wraps back to the first finite value");
        wait.SetCurrentValue(TimeWheel.ValueProperty, 47);
        Check(((TextBlock)wait.FindName("SelectedTime")).Text == "47" &&
            ((TextBlock)wait.FindName("SelectedUnit")).Text == (string)Application.Current.Resources["Lang_WheelSeconds"],
            "seconds display includes the unit without a clock format");
        TurnWheel(wait, "UnlimitedChoice");
        Check(wait.Value == 0 && ((TextBlock)wait.FindName("SelectedTime")).Text == (string)Application.Current.Resources["Lang_WheelUnlimited"],
            "unlimited wait is a separate named choice");
        TurnWheel(wait, "FiniteChoice");
        Check(wait.Value == 47, "selecting the finite value restores the last timeout");
        await Settle();
        TurnWheel(wait, "UnlimitedChoice");
        await Settle();
        Check(Stored(configFile, "Behavior", "ResumeTimerAfterUnlock") == "true" &&
            Stored(configFile, "Behavior", "UseCompactReminder") == "true" &&
            Stored(configFile, "Behavior", "ReminderWaitSeconds") == "0", "lock policy, reminder mode and unlimited wait save automatically");
        Check(Stored(configFile, "Behavior", "LastFiniteReminderWaitSeconds") == "47",
            "unlimited waiting preserves the last finite timeout in the configuration");

        var reminder = Named<TimeWheel>(window, "Lang_Notificationinterval");
        reminder.SetCurrentValue(TimeWheel.ValueProperty, 31);
        await Settle();
        Check(Stored(configFile, "General", "WarnTime") == "31", "valid interval saves automatically");

        reminder.SetCurrentValue(TimeWheel.ValueProperty, 420);
        TurnWheel(reminder, "MinorNext");
        Check(reminder.IsDuration && !reminder.UsesSeconds && reminder.Value == 1,
            "single minutes wheel wraps within the allowed reminder range");
        Check(((TextBlock)reminder.FindName("SelectedTime")).Text == "1" &&
            ((TextBlock)reminder.FindName("SelectedUnit")).Text == (string)Application.Current.Resources["Lang_WheelMinute"],
            "minute values display their unit");
        ((ToggleButton)reminder.FindName("PickerToggle")).SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        await Task.Delay(150);
        var presetPopup = (Popup)reminder.FindName("Picker");
        var preset = Visuals<Button>(presetPopup.Child).Single(button => Equals(button.Content, 60));
        preset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, preset));
        Check(reminder.Value == 60 && !presetPopup.IsOpen, "a minute preset selects and closes the wheel");
        reminder.SetCurrentValue(TimeWheel.ValueProperty, 31);
        var sound = Visuals<CheckBox>(window).Single(check => check.Name == "BreakEndSoundEnabled");
        sound.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        await Settle();
        Check(Stored(configFile, "General", "WarnTime") == "31" &&
            Stored(configFile, "General", "Sound") == "false", "other controls save independently of the duration wheel");

        var locked = Stored(configFile, "General", "WarnTime");
        using (File.Open(configFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            reminder.SetCurrentValue(TimeWheel.ValueProperty, 32);
            await Settle();
            Check(model.HasSaveError && Stored(configFile, "General", "WarnTime") == locked,
                "failed write keeps the previous XML and exposes a retry");
        }
        model.retrySaveCommand.Execute(null);
        Check(!model.HasSaveError && Stored(configFile, "General", "WarnTime") == "32",
            "retry saves the pending value");

        model.previewCommand.Execute(null);
        window.UpdateLayout();
        Check(tabs.SelectedIndex == 2 && model.SelectedAppearanceIndex == 1 &&
            model.ReminderPreview.CanEditText, "preview is reachable from reminder settings");
        var reminderText = Named<TextBox>(window, "Lang_SettingsReminderText");
        Check(reminderText.TextAlignment == TextAlignment.Center, "ordinary text fields center their content");
        const string text = "CI reminder text {t}";
        model.ReminderPreview.Text = text;
        await Settle();
        var preview = model.ReminderPreview;
        string screenName = preview.SelectedDisplay.Screen.DeviceName.Replace("\\", "");
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UI", preview.SelectedThemeName + "_" + screenName + ".json");
        Check(File.ReadAllText(path).Contains(text) && !model.ReminderPreview.HasDraft,
            "reminder layout text saves automatically");

        model.SelectedAppearanceIndex = 0;
        window.UpdateLayout();
        var theme = Named<ComboBox>(window, "Lang_Theme");
        var autoDark = Named<CheckBox>(window, "Lang_Switchtodarkthemeautomatically");
        autoDark.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        window.UpdateLayout();
        var darkStart = Named<TimeWheel>(window, "Lang_SettingsDarkStart");
        darkStart.SetCurrentValue(TimeWheel.ValueProperty, 19 * 60 + 45);
        await Settle();
        Check(!darkStart.IsDuration && ((TextBlock)darkStart.FindName("SelectedTime")).Text == "19:45" &&
            Stored(configFile, "Style", "AutoDarkStartH") == "19" &&
            Stored(configFile, "Style", "AutoDarkStartM") == "45", "dark theme time wheel saves the hour and minute");
        autoDark.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        theme.SetCurrentValue(Selector.SelectedValueProperty, "Dark");
        await Settle();
        Check(Equals(Application.Current.Resources["ThemeName"], "Dark") &&
            XElement.Load(configFile).Element("Style").Element("Theme").Element("ThemeName").Value == "Dark",
            "theme selection applies and saves automatically");

        model.SelectedAppearanceIndex = 1;
        window.UpdateLayout();
        var animation = Named<ComboBox>(window, "Lang_Fullscreennotificationanimation");
        var tip = (Project1UIWindow)WindowManager.GetWindows("TipWindow").First();
        Check(animation.IsEnabled && animation.Items.Count == 4 &&
            ((AnimationModel)animation.SelectedItem).AnimationType == Project1UIWindow.AnimationType.None && !tip.IsAnimation,
            "fullscreen offers one enabled selector and defaults to no animation");

        await VerifyStatisticsPresentation(window);

        animation.SetCurrentValue(Selector.SelectedItemProperty,
            model.Model.Animations.Single(item => item.AnimationType == Project1UIWindow.AnimationType.Opacity));
        await Settle();
        Check(tip.IsAnimation && tip.WindowAnimationType == Project1UIWindow.AnimationType.Opacity,
            "choosing a fullscreen transition still enables it");

        tip.WShow();
        await Task.Delay(1250);
        Check(tip.IsVisible && tip.Opacity > 0.95, "fullscreen fade-in ends with a visible reminder");
        tip.WHide();
        await Task.Delay(1250);
        Check(!tip.IsVisible, "fullscreen fade-out hides the reminder");

        animation.SetCurrentValue(Selector.SelectedItemProperty, model.Model.Animations[0]);
        await Settle();
        Check(!tip.IsAnimation, "choosing no fullscreen animation still disables the transition");
        tip.WShow();
        Check(tip.IsVisible && tip.Opacity > 0.95, "fullscreen shows immediately after switching off an animation");
        tip.WHide();

        tabs.SelectedIndex = 1;
        window.UpdateLayout();
        Check(Named<CheckBox>(window, "Lang_Tomato_IsEnabledInteractiveModel") != null &&
            Equals(Application.Current.Resources["Lang_Tomato_IsEnabledInteractiveModel"], "每轮工作前确认"),
            "the Pomodoro switch is named for confirmation before each work session");

        tabs.SelectedIndex = 4;
        window.UpdateLayout();
        var language = Named<ComboBox>(window, "Lang_Language");
        var locales = new[]
        {
            new { Id = "zh-TW", Tag = "zh-tw", Name = "繁體中文", Display = "外觀與熒幕" },
            new { Id = "ja", Tag = "ja-jp", Name = "日本語", Display = "外観とディスプレイ" },
            new { Id = "ko", Tag = "ko-kr", Name = "한국어", Display = "모양 및 디스플레이" },
            new { Id = "en", Tag = "en-us", Name = "English", Display = "Appearance & displays" },
        };
        model.ReminderPreview.SelectedThemeName = "Dark";
        var languageResources = Application.Current.Resources.MergedDictionaries;
        var baselineKeys = new HashSet<object>(languageResources.Single(dictionary =>
            dictionary.Source?.OriginalString.EndsWith("/Language/zh.xaml") == true).Keys.Cast<object>());
        foreach (var locale in locales)
        {
            var choice = model.Model.Languages.Single(item => item.Value == locale.Id);
            language.SetCurrentValue(Selector.SelectedItemProperty, choice);
            await Settle();
            Check(choice.DisplayName == locale.Name && window.Language.IetfLanguageTag == locale.Tag &&
                XElement.Load(configFile).Element("Style").Element("Language").Element("Value").Value == locale.Id,
                "language selection applies and saves automatically: " + locale.Id);
            var dictionary = languageResources.Single(item =>
                item.Source?.OriginalString.EndsWith("/Language/" + locale.Id + ".xaml") == true);
            Check(baselineKeys.SetEquals(dictionary.Keys.Cast<object>()) &&
                Equals(((TabItem)tabs.Items[2]).Header, locale.Display),
                "language resources cover and update the interface: " + locale.Id);
            var tray = Service<TrayService>();
            Check(((string)TrayCall(tray, "BuildReminderDiagnostic")).Contains(
                string.Format((string)dictionary["Lang_TrayCurrent"], "")) &&
                ((string)TrayCall(tray, "FormatLastReminder")) == (string)dictionary["Lang_TrayOutcome_None"],
                "tray status uses the selected language and initializes without a decision: " + locale.Id);
            Check(model.ReminderPreview.Text == (string)dictionary["Lang_DefaultBreakMessage"] &&
                model.Model.PreAlertSubtitle == (string)dictionary["Lang_DefaultPreAlertSubtitle"] &&
                File.ReadAllText(path).Contains(text), "shipped reminder text is localized and custom text is preserved: " + locale.Id);
        }
        model.ReminderPreview.SelectedThemeName = "Blue";
        Check(model.ReminderPreview.Text == text, "switching languages preserves the displayed custom reminder text");

        tabs.SelectedIndex = 6;
        window.UpdateLayout();
        var urls = Visuals<Project1UIButton>(window)
            .Where(button => button.Command == model.openurlCommand)
            .Select(button => button.CommandParameter as string).ToArray();
        const string repository = "https://github.com/TextbookStyle/ProjectEye-Continued";
        foreach (var suffix in new[] { "/releases", "/graphs/contributors", "#使用帮助", "/issues/new" })
        {
            Check(urls.Contains(repository + suffix), "About link " + suffix);
        }
        Check(Visuals<Project1UIButton>(window).Any(button => button.Command == model.updateCommand),
            "in-app update check remains available");

        tabs.SelectedIndex = 0;
        window.UpdateLayout();
        var closingInterval = Named<TimeWheel>(window, "Lang_Notificationinterval");
        closingInterval.SetCurrentValue(TimeWheel.ValueProperty, 33);
        window.Close();
        Check(Stored(configFile, "General", "WarnTime") == "33" && config.options.General.WarnTime == 33,
            "closing flushes a pending edit");
    }

    private static async Task VerifyStatisticsPresentation(Window settings)
    {
        var records = Service<StatisticService>();
        records.Add(StatisticType.WorkingTime, 0.51);
        records.Add(StatisticType.ResetTime, 20);
        records.Add(StatisticType.SkipCount, 1);
        records.Save();
        var pending = typeof(StatisticService).GetProperty("HasPendingChanges", InstancePrivate);
        for (int attempt = 0; attempt < 100 && (bool)pending.GetValue(records); attempt++)
            await Task.Delay(30);
        Check(!(bool)pending.GetValue(records), "sample statistics were saved");

        var sections = (TabControl)settings.FindName("Sections");
        int previous = sections.SelectedIndex;
        double width = settings.Width;
        sections.SelectedIndex = 5;
        settings.UpdateLayout();
        var window = (StatisticsView)settings.FindName("ClassicStatistics");
        Check(window.IsVisible && ((TabItem)sections.Items[5]).Header.Equals(Application.Current.Resources["Lang_Statistics"]),
            "the settings sidebar opens statistics just above About");
        try
        {
            settings.Width = settings.MinWidth;
            window.UpdateLayout();
            var calendar = (Calendar)window.FindName("StatisticsCalendar");
            var week = (System.Windows.Controls.Primitives.UniformGrid)window.FindName("WeekBars");
            var range = (TextBlock)window.FindName("WeekRange");
            var warning = (TextBlock)window.FindName("LongestValue");
            var datePopup = (Popup)window.FindName("DatePopup");
            var chooseDate = (Button)window.FindName("ChooseDate");
            Check(!datePopup.IsOpen && window.FindName("DayCard") is Border,
                "classic statistics groups the day and week in one card with the calendar closed");
            chooseDate.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, chooseDate));
            Check(datePopup.IsOpen, "classic date picker opens on demand");
            Check(week.Children.Count == 7 && calendar.SelectedDate == DateTime.Today &&
                window.FindName("StatisticsTabs") == null && warning != null &&
                ((SolidColorBrush)window.Background).Color.ToString() ==
                    (SystemParameters.HighContrast ? SystemColors.WindowColor.ToString() : "#FF14181D"),
                "classic statistics has a day picker, timeline and one weekly chart in graphite");
            string thisWeek = range.Text;
            calendar.SelectedDate = DateTime.Today.AddDays(-9);
            Check(range.Text != thisWeek && week.Children.Count == 7 && !datePopup.IsOpen,
                "classic date selection updates the timeline and weekly chart");
            var today = (Button)window.FindName("ReturnToday");
            calendar.DisplayMode = CalendarMode.Year;
            today.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, today));
            Check(calendar.SelectedDate == DateTime.Today && calendar.DisplayDate == DateTime.Today &&
                calendar.DisplayMode == CalendarMode.Month && range.Text == thisWeek,
                "classic Go to today restores the selected date, calendar month and week");
            Check(records.GetTodayData().WorkingTime == 0.51 && records.GetTodayData().SkipCount == 1,
                "hidden statistics continue to be collected");
            var tray = Service<TrayService>();
            var menu = (ContextMenu)typeof(TrayService).GetField("contextMenu", InstancePrivate).GetValue(tray);
            if (!SystemParameters.HighContrast)
                Check(((SolidColorBrush)menu.Resources["TrayBackground"]).Color.ToString() == "#FF202930" &&
                    ((SolidColorBrush)menu.Resources["TrayAccent"]).Color.ToString() == "#FF83CAF0",
                    "the tray uses the same graphite surface and light blue accent");
            var theme = Service<ThemeService>();
            theme.SetTheme("Blue");
            Check(((SolidColorBrush)window.Background).Color.ToString() ==
                (SystemParameters.HighContrast ? SystemColors.WindowColor.ToString() : "#FFF9F9F9"),
                "the embedded statistics view follows the settings light palette");
            theme.SetTheme("Dark");
        }
        finally
        {
            sections.SelectedIndex = previous;
            settings.Width = width;
            settings.UpdateLayout();
        }

        object Session(string method, params object[] arguments) =>
            records.GetType().GetMethod(method, InstancePrivate).Invoke(records, arguments);
        object[] ReadTimeline() => ((System.Collections.IEnumerable)Session("ReadTimeline", DateTime.Today)).Cast<object>().ToArray();
        string SegmentKind(object slice) => slice.GetType().GetProperty("Kind").GetValue(slice).ToString();
        bool SegmentActive(object slice) => (bool)slice.GetType().GetProperty("Active").GetValue(slice);
        var before = records.GetTodayData();
        Session("EndEyeSession", false);
        var earlier = ReadTimeline().Length;
        Session("BeginEyeSession");
        await Task.Delay(1100);
        var active = ReadTimeline();
        Check(active.Length == earlier + 1 && SegmentKind(active.Last()) == "Screen" && SegmentActive(active.Last()),
            "the timeline shows the active screen segment once");
        records.Save();
        for (int attempt = 0; attempt < 100 && (bool)pending.GetValue(records); attempt++)
            await Task.Delay(30);
        Session("EndEyeSession", true);
        var waiting = records.GetTodayData();
        Check(waiting.LongestSessionSeconds >= 1 && waiting.CompletedIntervals == before.CompletedIntervals,
            "a recorded session contributes to longest time before the break completes");
        await Task.Delay(1100);
        Session("CompleteEyeRest");
        Session("CompleteEyeRest");
        var completed = records.GetTodayData();
        Check(completed.CompletedIntervals == before.CompletedIntervals + 1 &&
            completed.CompletedIntervalSeconds > before.CompletedIntervalSeconds, "a completed break adds exactly one interval sample");
        Session("BeginEyeSession");
        await Task.Delay(1100);
        Session("EndEyeSession", true);
        await Task.Delay(1100);
        Session("EndEyeSession", false);
        Session("CompleteEyeRest");
        Check(records.GetTodayData().CompletedIntervals == completed.CompletedIntervals,
            "an interrupted break does not affect the average interval");
        records.Save();
        for (int attempt = 0; attempt < 100 && (bool)pending.GetValue(records); attempt++)
            await Task.Delay(30);
        var stored = records.GetData(allowUnavailable: false).Single(row => row.Date == DateTime.Today);
        Check(stored.CompletedIntervals == completed.CompletedIntervals &&
            stored.CompletedIntervalSeconds == completed.CompletedIntervalSeconds &&
            stored.LongestSessionSeconds >= completed.LongestSessionSeconds, "timing samples survive a SQLite round trip");
        var history = ReadTimeline().Skip(earlier).ToArray();
        Check(history.Select(SegmentKind).SequenceEqual(new[] { "Screen", "CompletedRest", "Screen", "InterruptedRest" }) &&
            history.All(slice => !SegmentActive(slice)), "saved timeline segments preserve order and completed versus interrupted breaks");
        Session("BeginEyeSession");
    }

    private static void VerifyAnimationMigration()
    {
        var resources = Service<SystemResourcesService>();
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "config.xml");
        byte[] original = File.ReadAllBytes(path);
        try
        {
            foreach (var state in new[]
            {
                new { Enabled = false, Animation = "Opacity", Expected = Project1UIWindow.AnimationType.None },
                new { Enabled = true, Animation = "Opacity", Expected = Project1UIWindow.AnimationType.Opacity },
                new { Enabled = true, Animation = "None", Expected = Project1UIWindow.AnimationType.None },
            })
            {
                var legacy = XElement.Load(path);
                var style = legacy.Element("Style");
                style.SetElementValue("IsStatisticsAnimationEnabled", state.Enabled);
                style.SetElementValue("IsAnimation", state.Enabled);
                style.Element("TipWindowAnimation").SetElementValue("AnimationType", state.Animation);
                style.Element("TipWindowAnimation").SetElementValue("ID", state.Animation == "None" ? 0 : 2);
                legacy.Save(path);

                var migrated = new ConfigService(resources);
                migrated.Init();
                Check(migrated.options.Style.TipWindowAnimation.AnimationType == state.Expected,
                    "legacy fullscreen transition is preserved: " + state.Enabled + "/" + state.Animation);
                Check(migrated.Save() && XElement.Load(path).Element("Style").Element("IsAnimation") == null &&
                    XElement.Load(path).Element("Style").Element("IsStatisticsAnimationEnabled") == null,
                    "saving migrated settings drops both removed animation switches");

                var reloaded = new ConfigService(resources);
                reloaded.Init();
                Check(reloaded.options.Style.TipWindowAnimation.AnimationType == state.Expected,
                    "the migrated fullscreen transition survives reload");
            }
        }
        finally
        {
            File.WriteAllBytes(path, original);
        }
    }

    private static async Task VerifyWorkSchedule()
    {
        var main = Service<MainService>();
        var config = Service<ConfigService>();
        var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "config.xml");
        var window = WindowManager.CreateWindowInScreen("OptionsWindow");
        window.Show();
        window.UpdateLayout();
        var model = (OptionsViewModel)window.DataContext;
        var toggle = Named<CheckBox>(window, "Lang_WorkScheduleEnabled");
        Check(toggle.IsChecked == false && model.WorkSchedule.Monday && !model.WorkSchedule.Sunday,
            "work hours are opt-in with weekdays preselected");
        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        window.UpdateLayout();
        var start = Named<TimeWheel>(window, "Lang_WorkScheduleStart");
        var end = Named<TimeWheel>(window, "Lang_WorkScheduleEnd");
        var anchor = (ToggleButton)start.FindName("PickerToggle");
        anchor.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        await Task.Delay(170);
        Check(((Popup)start.FindName("Picker")).IsOpen, "work-hour selector opens the two-column wheel");
        start.SetCurrentValue(TimeWheel.ValueProperty, 23 * 60 + 59);
        TurnWheel(start, "MajorNext");
        Check(start.Value == 59, "hours wheel wraps from 23 to 00");
        TurnWheel(start, "MinorNext");
        Check(start.Value == 0, "minutes wheel wraps independently from 59 to 00");
        ScrollWheel(start, "MinorColumn", Mouse.MouseWheelDeltaForOneLine);
        Check(start.Value == 59, "mouse wheel scroll wraps through the minutes column");
        TurnWheel(start, "MajorPrevious");
        Check(start.Value == 23 * 60 + 59, "both clock wheels wrap in reverse");
        anchor.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        start.SetCurrentValue(TimeWheel.ValueProperty, 510);
        end.SetCurrentValue(TimeWheel.ValueProperty, 1055);
        var sunday = Named<ToggleButton>(window, "Lang_SettingsSunday");
        Check(!(sunday is CheckBox), "weekday selection uses a themed toggle button");
        sunday.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        await Settle();
        var left = start.TransformToAncestor(window).Transform(new Point());
        var right = end.TransformToAncestor(window).Transform(new Point());
        Check(Math.Abs(left.Y - right.Y) < 2 && right.X > left.X && right.X - left.X < 210,
            "work-hour inputs are paired on one line");
        var saved = XElement.Load(configPath).Element("Behavior").Element("WorkSchedule");
        Check((string)saved.Element("Enabled") == "true" && (string)saved.Element("StartMinute") == "510" &&
            (string)saved.Element("EndMinute") == "1055" && ((string)saved.Element("Days")).Contains("Sunday"),
            "work hours and selected days save automatically");

        start.SetCurrentValue(TimeWheel.ValueProperty, 22 * 60);
        window.UpdateLayout();
        Check(model.WorkSchedule.IsOvernight && Visuals<TextBlock>(window).Any(text => text.IsVisible &&
            Equals(text.Text, Application.Current.Resources["Lang_SettingsNextDay"])), "overnight range identifies the next day");
        start.SetCurrentValue(TimeWheel.ValueProperty, end.Value);
        await Settle();
        Check(model.WorkSchedule.HasError &&
            XElement.DeepEquals(saved, XElement.Load(configPath).Element("Behavior").Element("WorkSchedule")),
            "equal start and end values leave the previous schedule intact");
        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        window.Close();
        Check(!config.options.Behavior.WorkSchedule.Enabled && config.options.Behavior.WorkSchedule.StartMinute == 510,
            "disabling with an invalid draft retains the last valid times");

        var friday = new DateTime(2026, 12, 4);
        var schedule = new WorkSchedule { Enabled = true, Days = WorkDays.Friday,
            StartMinute = 22 * 60, EndMinute = 2 * 60 };
        Check(ActiveStart(schedule, friday.AddHours(21).AddMinutes(59)) == null &&
            ActiveStart(schedule, friday.AddHours(22)) == friday.AddHours(22) &&
            ActiveStart(schedule, friday.AddDays(1).AddHours(1)) == friday.AddHours(22) &&
            ActiveStart(schedule, friday.AddDays(1).AddHours(2)) == null &&
            ActiveStart(schedule, friday.AddDays(1).AddHours(22)) == null,
            "overnight windows include the start, exclude the end, and use the start day");
        Check(NextStart(schedule, friday.AddHours(21)) == friday.AddHours(22) &&
            NextStart(schedule, friday.AddHours(22)) == friday.AddDays(7).AddHours(22) &&
            NextStart(schedule, friday.AddDays(1).AddHours(1)) == friday.AddDays(7).AddHours(22) &&
            NextStart(new WorkSchedule(), friday) == null,
            "next work-hour start observes enabled days across midnight and a full week");
        schedule.StartMinute = 9 * 60;
        schedule.EndMinute = 18 * 60;
        Check(ActiveStart(schedule, friday.AddHours(9)) == friday.AddHours(9) &&
            ActiveStart(schedule, friday.AddHours(18)) == null &&
            ActiveStart(schedule, friday.AddDays(7).AddHours(10)) == friday.AddDays(7).AddHours(9),
            "a later work window has a distinct start even when both readings are inside work hours");

        config.options.General.LeaveListener = false;
        config.options.General.Sound = false;
        config.options.General.RestTime = 1;
        config.options.Style.IsTipAsk = true;
        config.options.Style.TipWindowAnimation = new AnimationModel();
        config.options.Behavior.UseCompactReminder = true;
        config.options.Behavior.ResumeTimerAfterUnlock = true;
        main.SetWarnTime(1);
        main.Start();
        var tip = (TipViewModel)WindowManager.GetWindows("TipWindow")[0].DataContext;
        var outside = RelativeSchedule(60, 120);
        var inside = RelativeSchedule(-40, 40);

        SetSchedule(config, outside);
        FireWorkTimer(main);
        Check(!main.IsWorkTimerRun() && !tip.IsAwaitingChoice, "outside work hours neither a timer nor a new reminder can start");
        var tray = Service<TrayService>();
        var now = DateTime.Now;
        Check(ReminderStateOf(main) == "OutsideHours" &&
            ((string)TrayCall(tray, "FormatReminderState", now, true)).Contains(NextStart(outside, now).Value.ToString("g")),
            "outside work hours the tray reports when the next window opens");

        SessionChange(main, SessionSwitchReason.SessionLock);
        SetSchedule(config, inside);
        Check(!main.IsWorkTimerRun(), "entering work hours while locked keeps timing stopped");
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(main.IsWorkTimerRun() && main.GetRestCountdownMinutes() > 0.99,
            "unlock within a new work window starts a full interval even with resume enabled");

        main.SetWarnTime(3);
        SetSchedule(config, RelativeSchedule(-20, 1));
        Check(ReminderStateOf(main) == "Counting" &&
            Equals(TrayCall(tray, "FormatReminderState", DateTime.Now, true),
                string.Format((string)Application.Current.Resources["Lang_TrayNoReminderBeforeEnd"],
                    Application.Current.Resources["Lang_TrayState_Counting"])),
            "a countdown crossing the work-hours boundary does not promise a reminder");
        main.SetWarnTime(1);
        SetSchedule(config, inside);

        FireWorkTimer(main);
        Check(tip.IsAwaitingChoice, "automatic reminders can appear within work hours");
        SetSchedule(config, outside);
        Check(!main.IsWorkTimerRun() && !tip.IsAwaitingChoice && tip.WaitingSeconds == null,
            "closing the work window dismisses an unanswered reminder");

        SetSchedule(config, inside);
        FireWorkTimer(main);
        tip.resetCommand.Execute(null);
        SetSchedule(config, outside);
        Check(tip.CountDownVisibility == Visibility.Visible, "an ongoing break can finish after work hours end");
        await Task.Delay(1250);
        Check(tip.CountDownVisibility == Visibility.Hidden && !main.IsWorkTimerRun(),
            "ending a break outside work hours leaves timing paused");

        config.options.General.Noreset = true;
        main.Pause(false);
        SetSchedule(config, inside);
        Check(!main.IsWorkTimerRun(), "a new work window does not override a manual pause");
        config.options.General.Noreset = false;
        SetSchedule(config, new WorkSchedule());
        main.Start();
        Check(main.IsWorkTimerRun(), "disabling work hours restores unrestricted timing when resumed");
    }

    private static WorkSchedule RelativeSchedule(int startOffset, int endOffset)
    {
        var now = DateTime.Now;
        return new WorkSchedule
        {
            Enabled = true,
            Days = WorkDays.Monday | WorkDays.Tuesday | WorkDays.Wednesday | WorkDays.Thursday |
                WorkDays.Friday | WorkDays.Saturday | WorkDays.Sunday,
            StartMinute = (int)now.AddMinutes(startOffset).TimeOfDay.TotalMinutes,
            EndMinute = (int)now.AddMinutes(endOffset).TimeOfDay.TotalMinutes
        };
    }

    private static void SetSchedule(ConfigService config, WorkSchedule schedule)
    {
        config.options.Behavior.WorkSchedule = schedule;
        if (!config.Save()) throw new InvalidOperationException("Could not save work hours.");
    }

    private static DateTime? ActiveStart(WorkSchedule schedule, DateTime timestamp) =>
        (DateTime?)typeof(WorkSchedule).GetMethod("GetActiveStart", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(schedule, new object[] { timestamp });

    private static DateTime? NextStart(WorkSchedule schedule, DateTime timestamp) =>
        (DateTime?)typeof(WorkSchedule).GetMethod("GetNextStart", InstancePrivate)
            .Invoke(schedule, new object[] { timestamp });

    private static string ReminderStateOf(MainService main) =>
        typeof(MainService).GetMethod("GetReminderState", InstancePrivate)
            .Invoke(main, new object[] { DateTime.Now }).ToString();

    private static string ReminderOutcomeOf(MainService main) =>
        typeof(MainService).GetProperty("LastReminderOutcome", InstancePrivate).GetValue(main).ToString();

    private static object TrayCall(TrayService tray, string method, params object[] args) =>
        typeof(TrayService).GetMethod(method, InstancePrivate).Invoke(tray, args);

    private static async Task VerifyReminderFeatures()
    {
        var main = Service<MainService>();
        var config = Service<ConfigService>();
        var behavior = config.options.Behavior;
        config.options.General.LeaveListener = false;
        config.options.General.RestTime = 2;
        behavior.ReminderWaitSeconds = 0;
        config.options.Style.IsTipAsk = true;
        config.options.Style.TipWindowAnimation = new AnimationModel();
        main.SetWarnTime(1);
        main.Start();
        await Task.Delay(700);

        await Task.Run(() => SessionChange(main, SessionSwitchReason.SessionLock));
        double beforeUnlock = main.GetRestCountdownMinutes();
        PowerChange(main, PowerModes.Suspend);
        Check(ReminderStateOf(main) == "Sleeping", "sleeping takes precedence over a locked session");
        PowerChange(main, PowerModes.Resume);
        await Task.Delay(300);
        Check(!main.IsWorkTimerRun() && main.GetRestCountdownMinutes() == beforeUnlock,
            "wake keeps the timer stopped while the session is locked");
        Check(ReminderStateOf(main) == "Locked", "waking while locked leaves the lock explanation visible");
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(main.IsWorkTimerRun() && Math.Abs(main.GetRestCountdownMinutes() - beforeUnlock) < 0.005,
            "unlock resumes with the previous remaining time");

        behavior.ResumeTimerAfterUnlock = false;
        PowerChange(main, PowerModes.Suspend);
        PowerChange(main, PowerModes.Resume);
        Check(main.IsWorkTimerRun() && main.GetRestCountdownMinutes() > 0.998,
            "restart policy restores the full interval on wake");
        var tray = Service<TrayService>();
        var pauseRequestedAt = DateTime.Now;
        TrayCall(tray, "SetNoReset", 1);
        var pauseUntil = (DateTime)typeof(TrayService).GetField("reminderPauseUntil", InstancePrivate).GetValue(tray);
        Check(pauseUntil >= pauseRequestedAt.AddHours(1) && pauseUntil <= DateTime.Now.AddHours(1),
            "the timed pause records its resume estimate");
        Check(ReminderStateOf(main) == "Paused" &&
            ((string)TrayCall(tray, "FormatReminderState", DateTime.Now, true)).Contains(pauseUntil.ToString("g")),
            "the tray gives the expected resume time for a timed pause");
        SessionChange(main, SessionSwitchReason.SessionLock);
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(!main.IsWorkTimerRun(), "unlock preserves the manual reminder pause");
        TrayCall(tray, "SetNoReset", -1);

        var fullWindows = WindowManager.GetWindows("TipWindow");
        var tip = (TipViewModel)fullWindows[0].DataContext;
        main.Start();
        using (var process = Process.GetCurrentProcess())
        {
            behavior.BreakProgressList.Add(process.ProcessName);
            behavior.IsBreakProgressList = true;
            var suppressionReason = typeof(MainService).GetMethod("GetSuppressionReason", InstancePrivate);
            behavior.IsFullScreenBreak = true;
            Check(suppressionReason.Invoke(main, new object[] { true }).ToString() == "Fullscreen" &&
                suppressionReason.Invoke(main, new object[] { false }).ToString() == "ConfiguredProgram",
                "a fullscreen foreground takes precedence over a listed process when both rules are enabled");
            behavior.IsFullScreenBreak = false;
            Check(suppressionReason.Invoke(main, new object[] { true }).ToString() == "ConfiguredProgram",
                "a fullscreen foreground is ignored when its suppression rule is off");
            FireWorkTimer(main);
            Check(ReminderStateOf(main) == "Counting" && ReminderOutcomeOf(main) == "ConfiguredProgram" &&
                !tip.IsAwaitingChoice && main.GetRestCountdownMinutes() > 0.98,
                "a configured running program skips the reminder, records the reason and starts a new interval");
            TrayCall(tray, "RefreshReminderStatus");
            var menu = (ContextMenu)typeof(TrayService).GetField("contextMenu", InstancePrivate).GetValue(tray);
            var diagnostic = (string)TrayCall(tray, "BuildReminderDiagnostic");
            var last = (string)((MenuItem)menu.Items[1]).Header;
            Check(((string)((MenuItem)menu.Items[0]).Header).Contains(
                (string)Application.Current.Resources["Lang_TrayState_Counting"]) &&
                last.Contains((string)Application.Current.Resources["Lang_TrayOutcome_ConfiguredProgram"]) &&
                diagnostic.Contains(typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion) &&
                diagnostic.Contains(last) && !diagnostic.Contains(process.ProcessName),
                "tray shows current and prior results separately and diagnostic omits the program name");

            config.options.Style.IsPreAlert = true;
            main.SetPreAlertAction(PreAlertAction.Break);
            FireWorkTimer(main);
            Check(ReminderStateOf(main) == "Counting" && ReminderOutcomeOf(main) == "PreAlertSkip" &&
                !tip.IsAwaitingChoice && !(bool)typeof(MainService).GetProperty("HasPreAlertDecision", InstancePrivate).GetValue(main),
                "choosing skip at the advance notice wins over program suppression and resets for the next cycle");
            config.options.Style.IsPreAlert = false;
            behavior.BreakProgressList.Remove(process.ProcessName);
            behavior.IsBreakProgressList = false;
        }

        Service<KeyboardShortcutsService>().SetBindings("F10", tip.resetCommand, "F11", tip.busyCommand);
        var showPractice = typeof(MainService).GetMethod("TryShowPracticeReminder", InstancePrivate);
        Check((bool)showPractice.Invoke(main, null), "a practice can be started while the normal timer is counting");
        var overlappingPractice = Application.Current.Windows.OfType<CompactTipWindow>().Single(window => window.IsVisible);
        FireWorkTimer(main);
        await Task.Delay(200);
        var compact = Application.Current.Windows.OfType<CompactTipWindow>().Single();
        Check(!overlappingPractice.IsVisible && !ReferenceEquals(compact, overlappingPractice) &&
            !(bool)showPractice.Invoke(main, null),
            "a due reminder closes the practice and prevents overlap until the user responds");
        Check(compact.IsVisible && !compact.ShowActivated && Math.Abs(compact.ActualWidth - 330) < 2 &&
            fullWindows.All(window => !window.IsVisible), "corner reminder shows without invoking fullscreen or activating itself (" +
            compact.IsVisible + ", " + compact.ShowActivated + ", " + compact.ActualWidth + ", " +
            fullWindows.Count(window => window.IsVisible) + " visible fullscreen windows)");
        var workArea = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
        var corner = compact.PointToScreen(new Point(compact.ActualWidth, compact.ActualHeight));
        Check(workArea.Right - corner.X >= 0 && workArea.Right - corner.X < 60 &&
            workArea.Bottom - corner.Y >= 0 && workArea.Bottom - corner.Y < 60,
            "corner reminder fits the lower right of the primary work area (" + corner + ")");
        Check(tip.IsAwaitingChoice && tip.WaitingSeconds == null && !main.IsWorkTimerRun(),
            "unlimited wait keeps the selection available without a countdown");
        Check(ReminderStateOf(main) == "Waiting" && ReminderOutcomeOf(main) == "Shown",
            "showing the reminder separates waiting for a choice from the displayed outcome");
        SendReminderKey(compact, Key.F11);
        Check(!compact.IsVisible && main.IsWorkTimerRun(), "skip dismisses the corner reminder and starts a fresh work interval");
        Check(ReminderOutcomeOf(main) == "ManualSkip" && ReminderStateOf(main) == "Counting",
            "the skip shortcut records a manual skip while the next interval counts down");

        behavior.ReminderWaitSeconds = 4;
        FireWorkTimer(main);
        await Task.Delay(1150);
        Check(tip.WaitingSeconds == 3 && Visuals<TextBlock>(compact).Any(text => text.IsVisible &&
            text.Text == tip.WaitingText), "corner reminder renders a decreasing wait time");
        SessionChange(main, SessionSwitchReason.SessionLock);
        Check(!compact.IsVisible && tip.WaitingSeconds == null && !main.IsWorkTimerRun(),
            "locking dismisses a pending corner reminder and clears its timeout");
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(main.IsWorkTimerRun() && !compact.IsVisible, "unlock starts a new interval after a dismissed reminder");

        behavior.UseCompactReminder = false;
        behavior.ReminderWaitSeconds = 1;
        behavior.IsHandleTimeoutRest = true;
        FireWorkTimer(main);
        await Task.Delay(150);
        string countdownLabel = string.Format((string)Application.Current.Resources["Lang_ReminderWaiting"], 1);
        Check(fullWindows.All(window => window.IsVisible && Visuals<TextBlock>(window).Any(text =>
            text.IsVisible && text.Text.Contains(countdownLabel))) && tip.WaitingSeconds == 1,
            "fullscreen shows the same countdown (" + string.Join(" | ", fullWindows.SelectMany(window =>
                Visuals<TextBlock>(window).Where(text => text.IsVisible).Select(text => text.Text))) + ")");
        await Task.Delay(1100);
        Check(!tip.IsAwaitingChoice && tip.CountDownVisibility == Visibility.Visible && tip.WaitingSeconds == null,
            "the configured timeout starts the break and clears the waiting countdown");
        Check(ReminderStateOf(main) == "Resting" && ReminderOutcomeOf(main) == "Shown",
            "starting a break changes the current state and preserves the last shown outcome");
        await Task.Delay(2200);
        Check(fullWindows.All(window => !window.IsVisible) && main.IsWorkTimerRun(),
            "a completed break hides the fullscreen windows and resumes eye-use timing");

        behavior.UseCompactReminder = true;
        behavior.IsHandleTimeoutRest = true;
        FireWorkTimer(main);
        SendReminderKey(compact, Key.F10);
        Check(tip.CountDownVisibility == Visibility.Visible && compact.IsVisible,
            "the corner reminder supports starting a break directly");
        PowerChange(main, PowerModes.Suspend);
        await Task.Delay(2250);
        Check(!compact.IsVisible && !main.IsWorkTimerRun(), "suspending cancels a break without its completion restarting the timer");
        PowerChange(main, PowerModes.Resume);
        Check(main.IsWorkTimerRun(), "wake starts a new interval after an interrupted break");

        behavior.IsHandleTimeoutRest = false;
        FireWorkTimer(main);
        await Task.Delay(1250);
        Check(!compact.IsVisible && !main.IsWorkTimerRun() && tip.WaitingSeconds == null,
            "the existing timeout alternative dismisses the reminder and enters the away state (" +
            compact.IsVisible + ", " + main.IsWorkTimerRun() + ", " + tip.WaitingSeconds + ")");
        Check(ReminderStateOf(main) == "Away" && ReminderOutcomeOf(main) == "TimedOut",
            "a waiting timeout reports the transition to away detection");
        SessionChange(main, SessionSwitchReason.SessionLock);
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(!main.IsWorkTimerRun(), "unlock preserves the away state");
        SetSchedule(config, RelativeSchedule(60, 120));
        Check(ReminderStateOf(main) == "Away", "a schedule change does not claim the timer will resume while the user is away");

        config.SaveOldOptions();
        config.options.General.IsTomatoMode = true;
        config.options.Tomato.IsEnabledInteractiveModel = false;
        config.options.Tomato.IsWorkStartSound = false;
        config.OnChanged();
        var tomato = Service<TomatoService>();
        var tomatoWork = (System.Windows.Threading.DispatcherTimer)typeof(TomatoService)
            .GetField("workTimer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tomato);
        Check(tomatoWork.IsEnabled && !main.IsWorkTimerRun(), "starting Pomodoro stops eye-use reminders");
        SetSchedule(config, RelativeSchedule(60, 120));
        Check(tomatoWork.IsEnabled && !main.IsWorkTimerRun(), "work hours do not stop a running Pomodoro");
        Check(ReminderStateOf(main) == "Pomodoro" && ReminderOutcomeOf(main) == "TimedOut",
            "Pomodoro takes precedence over work hours and retains the prior reminder outcome");
        PowerChange(main, PowerModes.Suspend);
        Check(!tomatoWork.IsEnabled, "suspend stops Pomodoro phase timing");
        PowerChange(main, PowerModes.Resume);
        Check(tomatoWork.IsEnabled && !main.IsWorkTimerRun(), "wake resumes the Pomodoro phase only");

        bool recording = config.options.General.Data;
        try
        {
            config.SaveOldOptions();
            config.options.General.Data = true;
            config.OnChanged();
            main.Start();
            var records = Service<StatisticService>();
            var watcher = (Stopwatch)typeof(StatisticService).GetField("sessionWatcher", InstancePrivate).GetValue(records);
            Check(watcher.IsRunning, "screen session is measured during Pomodoro work");
            var samples = records.GetTodayData().CompletedIntervals;
            await Task.Delay(1100);
            typeof(TomatoService).GetMethod("WorkTimer_Tick", InstancePrivate).Invoke(tomato, new object[] { null, EventArgs.Empty });
            Check(!watcher.IsRunning && records.GetTodayData().CompletedIntervals == samples,
                "Pomodoro rest pauses the continuous session before adding an average sample");
            typeof(TomatoService).GetMethod("RestTimer_Tick", InstancePrivate).Invoke(tomato, new object[] { null, EventArgs.Empty });
            Check(watcher.IsRunning && records.GetTodayData().CompletedIntervals == samples + 1,
                "completing Pomodoro rest adds an interval and starts a new session");
        }
        finally
        {
            config.SaveOldOptions();
            config.options.General.Data = recording;
            config.OnChanged();
        }
    }

    private static void SessionChange(MainService main, SessionSwitchReason reason) =>
        CallMain(main, "OnSessionSwitch", new SessionSwitchEventArgs(reason));

    private static void PowerChange(MainService main, PowerModes mode) =>
        CallMain(main, "OnPowerModeChanged", new PowerModeChangedEventArgs(mode));

    private static void FireWorkTimer(MainService main) => CallMain(main, "timer_Tick", EventArgs.Empty);

    private static void SendReminderKey(Window window, Key key)
    {
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window),
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static void CallMain(MainService main, string name, EventArgs args) =>
        typeof(MainService).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(main, new object[] { null, args });

    private static void TurnWheel(TimeWheel wheel, string buttonName)
    {
        var button = (ButtonBase)wheel.FindName(buttonName);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static void ScrollWheel(TimeWheel wheel, string columnName, int delta)
    {
        var column = (FrameworkElement)wheel.FindName(columnName);
        column.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
            Source = column
        });
    }

    private static Task Settle() => Task.Delay(850);

    private static string Stored(string path, string section, string name) =>
        XElement.Load(path).Element(section)?.Element(name)?.Value;

    private static T Service<T>() => (T)WindowManager.serviceCollection.GetInstance(typeof(T).FullName);

    private static T Named<T>(DependencyObject root, string resource) where T : DependencyObject =>
        Visuals<T>(root).Single(item => AutomationProperties.GetName(item) == (string)Application.Current.Resources[resource]);

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
    }

    private static void Check(bool passed, string description)
    {
        if (!passed) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }
}
