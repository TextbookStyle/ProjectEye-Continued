using Project1.UI.Controls;
using ProjectEye;
using ProjectEye.Core;
using ProjectEye.Core.Net;
using ProjectEye.Core.Service;
using ProjectEye.ViewModels;
using ProjectEye.Views;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Xml.Linq;

internal static class SettingsSmoke
{
    private static int result = 1;

    [STAThread]
    private static int Main(string[] args)
    {
        var app = new App();
        app.OnServiceInitialized += async () =>
        {
            try
            {
                await VerifySettings(args.Single());
                await VerifyReminderFeatures();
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

        Check(model.Model.Version == version && model.Model.VersionLink.EndsWith("/" + version),
            "About page version and tag link match the release");
        var update = new GithubRelease("", version);
        update.Info.DownloadUrl = "https://example.invalid/ProjectEye.zip";
        update.Info.Version = "1.0.0";
        Check(!update.IsCanUpdate(), "update checker rejects a downgrade");
        update.Info.Version = version;
        Check(!update.IsCanUpdate(), "update checker ignores the current version");

        Check(Visuals<Project1UIButton>(window).All(button =>
            !Equals(button.Content, Application.Current.Resources["Lang_Apply"])), "no Apply button");
        var selected = Visuals<TabItem>(tabs).Single(item => item.IsSelected);
        var border = (Border)selected.Template.FindName("Surface", selected);
        var bounds = border.TransformToAncestor(tabs).TransformBounds(new Rect(border.RenderSize));
        Check(bounds.Width > 100 && bounds.Height >= 42 && bounds.Bottom < tabs.ActualHeight,
            "selected navigation border is fully arranged (" + bounds + ")");

        var configDefaults = config.options.Behavior;
        Check(!configDefaults.UseCompactReminder && !configDefaults.ResumeTimerAfterUnlock &&
            configDefaults.ReminderWaitSeconds == 30, "existing reminder settings have compatible defaults");
        Named<CheckBox>(window, "Lang_SettingsResumeTimer").SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Named<CheckBox>(window, "Lang_SettingsCompactReminder").SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Named<TextBox>(window, "Lang_SettingsReminderWait").SetCurrentValue(TextBox.TextProperty, "0");
        await Settle();
        Check(Stored(configFile, "Behavior", "ResumeTimerAfterUnlock") == "true" &&
            Stored(configFile, "Behavior", "UseCompactReminder") == "true" &&
            Stored(configFile, "Behavior", "ReminderWaitSeconds") == "0", "lock policy, reminder mode and unlimited wait save automatically");

        var reminder = Named<TextBox>(window, "Lang_Notificationinterval");
        reminder.SetCurrentValue(TextBox.TextProperty, "31");
        await Settle();
        Check(Stored(configFile, "General", "WarnTime") == "31", "valid interval saves automatically");

        reminder.SetCurrentValue(TextBox.TextProperty, "9");
        reminder.SetCurrentValue(TextBox.TextProperty, "99999");
        var sound = Visuals<CheckBox>(window).Single(check => check.Name == "BreakEndSoundEnabled");
        sound.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        await Settle();
        Check(Stored(configFile, "General", "WarnTime") == "31" &&
            Stored(configFile, "General", "Sound") == "false", "invalid input leaves the prior value and other controls still save");

        var locked = Stored(configFile, "General", "WarnTime");
        using (File.Open(configFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            reminder.SetCurrentValue(TextBox.TextProperty, "32");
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
        const string text = "CI reminder text {t}";
        model.ReminderPreview.Text = text;
        await Settle();
        var path = Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UI"), "*.json").Single();
        Check(File.ReadAllText(path).Contains(text) && !model.ReminderPreview.HasDraft,
            "reminder layout text saves automatically");

        model.SelectedAppearanceIndex = 0;
        window.UpdateLayout();
        var theme = Named<ComboBox>(window, "Lang_Theme");
        theme.SetCurrentValue(Selector.SelectedValueProperty, "Dark");
        await Settle();
        Check(Equals(Application.Current.Resources["ThemeName"], "Dark") &&
            XElement.Load(configFile).Element("Style").Element("Theme").Element("ThemeName").Value == "Dark",
            "theme selection applies and saves automatically");

        tabs.SelectedIndex = 4;
        window.UpdateLayout();
        var language = Named<ComboBox>(window, "Lang_Language");
        language.SetCurrentValue(Selector.SelectedItemProperty, model.Model.Languages.Single(item => item.Value == "en"));
        await Settle();
        Check(window.Language.IetfLanguageTag == "en-us" &&
            XElement.Load(configFile).Element("Style").Element("Language").Element("Value").Value == "en",
            "language selection applies and saves automatically");

        tabs.SelectedIndex = 5;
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
        var closingInterval = Named<TextBox>(window, "Lang_Notificationinterval");
        closingInterval.SetCurrentValue(TextBox.TextProperty, "33");
        window.Close();
        Check(Stored(configFile, "General", "WarnTime") == "33" && config.options.General.WarnTime == 33,
            "closing flushes a pending edit");
    }

    private static async Task VerifyReminderFeatures()
    {
        var main = Service<MainService>();
        var config = Service<ConfigService>();
        var behavior = config.options.Behavior;
        config.options.General.LeaveListener = false;
        config.options.General.RestTime = 2;
        config.options.Style.IsTipAsk = true;
        config.options.Style.IsAnimation = false;
        main.SetWarnTime(1);
        main.Start();
        await Task.Delay(700);

        await Task.Run(() => SessionChange(main, SessionSwitchReason.SessionLock));
        double beforeUnlock = main.GetRestCountdownMinutes();
        PowerChange(main, PowerModes.Suspend);
        PowerChange(main, PowerModes.Resume);
        await Task.Delay(300);
        Check(!main.IsWorkTimerRun() && main.GetRestCountdownMinutes() == beforeUnlock,
            "wake keeps the timer stopped while the session is locked");
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(main.IsWorkTimerRun() && Math.Abs(main.GetRestCountdownMinutes() - beforeUnlock) < 0.005,
            "unlock resumes with the previous remaining time");

        behavior.ResumeTimerAfterUnlock = false;
        PowerChange(main, PowerModes.Suspend);
        PowerChange(main, PowerModes.Resume);
        Check(main.IsWorkTimerRun() && main.GetRestCountdownMinutes() > 0.998,
            "restart policy restores the full interval on wake");
        config.options.General.Noreset = true;
        main.Pause(false);
        SessionChange(main, SessionSwitchReason.SessionLock);
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(!main.IsWorkTimerRun(), "unlock preserves the manual reminder pause");
        config.options.General.Noreset = false;

        var fullWindows = WindowManager.GetWindows("TipWindow");
        var tip = (TipViewModel)fullWindows[0].DataContext;
        main.Start();
        FireWorkTimer(main);
        await Task.Delay(200);
        var compact = Application.Current.Windows.OfType<CompactTipWindow>().Single();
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
        tip.busyCommand.Execute(null);
        Check(!compact.IsVisible && main.IsWorkTimerRun(), "skip dismisses the corner reminder and starts a fresh work interval");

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
        await Task.Delay(2200);
        Check(fullWindows.All(window => !window.IsVisible) && main.IsWorkTimerRun(),
            "a completed break hides the fullscreen windows and resumes eye-use timing");

        behavior.UseCompactReminder = true;
        behavior.IsHandleTimeoutRest = true;
        FireWorkTimer(main);
        tip.resetCommand.Execute(null);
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
        SessionChange(main, SessionSwitchReason.SessionLock);
        SessionChange(main, SessionSwitchReason.SessionUnlock);
        Check(!main.IsWorkTimerRun(), "unlock preserves the away state");

        config.SaveOldOptions();
        config.options.General.IsTomatoMode = true;
        config.options.Tomato.IsEnabledInteractiveModel = false;
        config.options.Tomato.IsWorkStartSound = false;
        config.OnChanged();
        var tomato = Service<TomatoService>();
        var tomatoWork = (System.Windows.Threading.DispatcherTimer)typeof(TomatoService)
            .GetField("workTimer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tomato);
        Check(tomatoWork.IsEnabled && !main.IsWorkTimerRun(), "starting Pomodoro stops eye-use reminders");
        PowerChange(main, PowerModes.Suspend);
        Check(!tomatoWork.IsEnabled, "suspend stops Pomodoro phase timing");
        PowerChange(main, PowerModes.Resume);
        Check(tomatoWork.IsEnabled && !main.IsWorkTimerRun(), "wake resumes the Pomodoro phase only");
    }

    private static void SessionChange(MainService main, SessionSwitchReason reason) =>
        CallMain(main, "OnSessionSwitch", new SessionSwitchEventArgs(reason));

    private static void PowerChange(MainService main, PowerModes mode) =>
        CallMain(main, "OnPowerModeChanged", new PowerModeChangedEventArgs(mode));

    private static void FireWorkTimer(MainService main) => CallMain(main, "timer_Tick", EventArgs.Empty);

    private static void CallMain(MainService main, string name, EventArgs args) =>
        typeof(MainService).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(main, new object[] { null, args });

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
