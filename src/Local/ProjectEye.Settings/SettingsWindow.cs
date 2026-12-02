using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using ProjectEye.Core;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Globalization.NumberFormatting;
using Windows.UI;
using Windows.System;
using Windows.UI.Core;

namespace ProjectEye.Settings;

public sealed partial class SettingsWindow : Window
{
    private const int StatisticsPage = 5;
    private static readonly string[] Icons = ["\uE823", "\uE916", "\uE790", "\uE765", "\uE713", "\uE9D9", "\uE946"];
    private readonly SettingsConnection connection;
    private readonly bool smokeTest;
    private readonly Dictionary<TextBox, Func<Task>> editorCommits = new();
    private bool closeAfterSaving;
    private bool soundPreviewPlaying;
    private Image? previewImage;
    private int previewRequest;
    private bool watchingLayout;
    private Action<string>? updateReminderText;
    private readonly Button retry;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer quickStartTimer;
    private Grid? welcomeView;
    private int welcomePreviewRequest;
    private Action<QuickStartProgress>? updateQuickStart;
    private bool refreshingQuickStart;
    private readonly Dictionary<string, FrameworkElement> fieldControls = new();
    private TextBlock? nextDay;
    private SettingsSnapshot snapshot = new();
    private bool rebuilding;
    private bool closed;
    private int selectedPage = -1;

    public SettingsWindow(string pipeName, bool smokeTest)
    {
        connection = new SettingsConnection(pipeName);
        this.smokeTest = smokeTest;
        Title = "Project Eye";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "ProjectEye.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1120, 790));

        InitializeComponent();
        quickStartTimer = DispatcherQueue.CreateTimer();
        quickStartTimer.Interval = TimeSpan.FromSeconds(1);
        quickStartTimer.Tick += async (_, _) => await RefreshQuickStartStatus();
        scroll.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width > 0) pageBody.Width = Math.Min(980, args.NewSize.Width);
        };
        retry = new Button();
        retry.Click += async (_, _) => await Request("retry", selectedPage);
        navigation.SelectionChanged += async (_, args) =>
        {
            if (!rebuilding && args.SelectedItem is NavigationViewItem item && item.Tag is int page && page != selectedPage)
            {
                selectedPage = page;
                await Request("load", page);
            }
        };
        AppWindow.Closing += async (_, args) =>
        {
            if (closeAfterSaving) return;
            args.Cancel = true;
            await CommitFocusedEditor();
            CommitFocusedNumber();
            await connection.DrainAsync();
            closeAfterSaving = true;
            Close();
        };
        Closed += (_, _) =>
        {
            closed = true;
            quickStartTimer.Stop();
            connection.Dispose();
        };
        navigation.Loaded += Start;
    }

    private Task CommitFocusedEditor() =>
        shellRoot.XamlRoot != null && FocusManager.GetFocusedElement(shellRoot.XamlRoot) is TextBox focused &&
        editorCommits.TryGetValue(focused, out var commit) ? commit() : Task.CompletedTask;

    private void CommitFocusedNumber()
    {
        if (shellRoot.XamlRoot == null || FocusManager.GetFocusedElement(shellRoot.XamlRoot) is not TextBox editor) return;
        for (var parent = VisualTreeHelper.GetParent(editor); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not NumberBox input) continue;
            // Setting Text runs the same NumberBox validation used on focus loss.
            input.Text = editor.Text;
            break;
        }
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        navigation.Loaded -= Start;
        try
        {
            await connection.ConnectAsync();
            selectedPage = 0;
            var initial = await Request("load", selectedPage);
            if (initial?.Welcome is { ShowOnLaunch: true } welcome)
                await ShowWelcome(welcome);
            if (smokeTest)
            {
                await VerifyWelcome();
                await VerifySettingsWindow();
            }
        }
        catch (Exception error) when (IsConnectionError(error) || smokeTest)
        {
            if (!smokeTest)
            {
                ShowConnectionError();
                return;
            }
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
            Close();
        }
    }

    private async Task VerifySettingsWindow()
    {
        await VerifyShellBackgrounds();
        string[] controls = ["resume", "interactive", "animation", "startShortcut", "language", "", "version"];
        for (int page = 0; page < controls.Length; page++)
        {
            selectedPage = page;
            navigation.SelectedItem = navigation.MenuItems[page];
            if (await Request("load", page) is not { Error: null })
                throw new InvalidOperationException($"Could not load WinUI settings page {page}.");

            if (page == StatisticsPage)
            {
                await VerifyStatisticsPage();
                continue;
            }
            var control = FindFieldControl(controls[page]);
            if (control is not FrameworkElement element || element.XamlRoot == null)
                throw new InvalidOperationException($"The WinUI settings control {controls[page]} was not mounted.");

            shellRoot.UpdateLayout();
            VerifyRowCenter(element);

            if (page == 0)
            {
                var toggle = (ToggleSwitch)FindFieldControl("resume")!;
                bool value = !toggle.IsOn;
                toggle.IsOn = value;
                await connection.DrainAsync();
                var updated = (await connection.SendAsync("load", page)).Fields.Single(field => field.Id == "resume");
                if (updated.IsOn != value) throw new InvalidOperationException("The WinUI toggle did not update the host.");
                await VerifyTimeInputs();
                await VerifyWaitSettings();
            }
            if (page == 1)
            {
                string[] sounds = snapshot.Fields.Where(field => field.Id is "soundStart" or "startAudio" or "soundEnd" or "endAudio")
                    .Select(field => field.Id).ToArray();
                string[] expected = ["soundStart", "startAudio", "soundEnd", "endAudio"];
                if (!sounds.SequenceEqual(expected))
                    throw new InvalidOperationException("The Pomodoro sound controls are out of order.");
                await VerifySoundPreview(page);
            }
            if (page == 2) await VerifyAppearancePage();
            if (page == 4)
            {
                SettingChoice[] expected =
                [
                    new("en", "English"), new("ja", "日本語"), new("ko", "한국어"),
                    new("zh-TW", "繁體中文"), new("zh", "简体中文")
                ];
                if (element is not ComboBox { ItemsSource: IEnumerable<SettingChoice> choices } ||
                    !choices.SequenceEqual(expected))
                    throw new InvalidOperationException("The language choices are out of order.");
            }
        }
        Close();
    }

    private FrameworkElement? FindFieldControl(string id) => fieldControls.GetValueOrDefault(id);

    private async Task VerifyWelcome()
    {
        async Task Until(Func<bool> condition, string message, int milliseconds = 4000)
        {
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && timeout.ElapsedMilliseconds < milliseconds) await Task.Delay(50);
            if (!condition()) throw new InvalidOperationException(message);
        }

        Button Action(string name) => (Button)(FindVisual(welcomeView!, name)
            ?? throw new InvalidOperationException("Missing welcome action: " + name));

        void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();

        if (welcomeView == null || navigation.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Fresh startup did not open the welcome view.");
        if (snapshot.Welcome is not { Title.Length: > 0, Purpose.Length: > 0, Example.Length: > 0, SettingsHint.Length: > 0 })
            throw new InvalidOperationException("The guide did not include the purpose, example and settings instructions.");
        shellRoot.UpdateLayout();
        await Until(() => FindVisual(welcomeView, "WelcomePreviewImage") is Image { Source: BitmapImage { PixelWidth: > 0 } },
            "The first preview was not rendered on startup.");
        var mode = (RadioButtons)FindVisual(welcomeView, "WelcomePreviewMode")!;
        var preview = (Image)FindVisual(welcomeView, "WelcomePreviewImage")!;
        var firstPreview = preview.Source;
        if (FindVisual(welcomeView, "WelcomeSkip") != null || !Equals(Action("WelcomeSettings").Content, snapshot.Welcome.Confirm))
            throw new InvalidOperationException("The guide should show one confirmation action.");
        await VerifyWelcomeWindowSizes(welcomeView, Action("WelcomePractice"), Action("WelcomeSettings"));

        bool compact = snapshot.Fields.Single(field => field.Id == "compact").IsOn;
        if (mode.SelectedIndex != (compact ? 1 : 0))
            throw new InvalidOperationException("The initial preview did not match the configured reminder style.");
        mode.SelectedIndex = compact ? 0 : 1;
        await Until(() => preview.Source is BitmapImage { PixelWidth: > 0 } && preview.Source != firstPreview,
            "The second reminder preview did not load.");
        if ((await connection.SendAsync("load", 0)).Fields.Single(field => field.Id == "compact").IsOn != compact)
            throw new InvalidOperationException("Switching the preview wrote the reminder style.");

        Invoke(Action("WelcomeSettings"));
        await Until(() => welcomeView == null && FindFieldControl("interval") is NumberBox,
            "Open settings did not reveal the reminder interval directly.");
        if ((await connection.SendAsync("load", 0)).Welcome is not { ShowOnLaunch: false })
            throw new InvalidOperationException("The welcome dismissal was not saved.");

        var reopen = (Button)FindVisual(pageBody, "ReopenWelcome")!;
        Invoke(reopen);
        await Until(() => welcomeView != null, "Settings did not reopen the welcome guide.");
        shellRoot.UpdateLayout();
        mode = (RadioButtons)FindVisual(welcomeView!, "WelcomePreviewMode")!;
        for (int index = 0; index < 2; index++)
        {
            mode.SelectedIndex = index;
            Invoke(Action("WelcomePractice"));
            var trial = System.Diagnostics.Stopwatch.StartNew();
            bool opened = false;
            while (trial.Elapsed < TimeSpan.FromSeconds(12))
            {
                var progress = (await connection.SendAsync("quickStartStatus", 0)).QuickStartProgress;
                opened |= progress?.State == "Open";
                if (opened && progress?.State == "Completed" &&
                    FindVisual(welcomeView!, "WelcomePracticeFeedback") is TextBlock feedback &&
                    feedback.Text == progress.Feedback && feedback.Visibility == Visibility.Visible) break;
                await Task.Delay(100);
            }
            if (trial.Elapsed >= TimeSpan.FromSeconds(12))
                throw new InvalidOperationException("The reminder preview did not complete: " + index);
        }
        Invoke(Action("WelcomeSettings"));
        await Until(() => welcomeView == null, "The guide did not close after optional practice.");
    }

    private async Task VerifyWelcomeWindowSizes(Grid view, Button practice, Button settings)
    {
        if (AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter presenter)
            throw new InvalidOperationException("Expected a resizable welcome window.");

        var originalSize = AppWindow.Size;
        double scale = shellRoot.XamlRoot.RasterizationScale;
        var column = (Grid)FindVisual(view, "WelcomeColumn")!;
        var purpose = (TextBlock)FindVisual(view, "WelcomePurpose")!;
        var preview = (Grid)FindVisual(view, "WelcomePreviewFrame")!;
        var sizes = new[] { new SizeInt32(420, 410), new SizeInt32(1000, 680) };

        void CheckLayout(string scenario)
        {
            var layout = new WelcomeLayout(view.ActualWidth, view.ActualHeight);
            var origin = column.TransformToVisual(view).TransformPoint(new Point());
            var previewOrigin = preview.TransformToVisual(view).TransformPoint(new Point());
            var practiceOrigin = practice.TransformToVisual(view).TransformPoint(new Point());
            if (Math.Abs(origin.X + column.ActualWidth / 2 - view.ActualWidth / 2) > 2 ||
                column.ActualWidth > view.ActualWidth + 1 || column.ActualHeight > layout.ColumnHeight + 1 ||
                Math.Abs(purpose.FontSize - layout.BodySize) > 1 || Math.Abs(preview.ActualHeight - layout.PreviewHeight) > 1 ||
                Math.Abs(previewOrigin.X + preview.ActualWidth / 2 - practiceOrigin.X - practice.ActualWidth / 2) > 2 ||
                practiceOrigin.Y < previewOrigin.Y + preview.ActualHeight ||
                FindVisual(view, "WelcomeIntroduction") is not ScrollViewer { ComputedVerticalScrollBarVisibility: Visibility.Collapsed })
                throw new InvalidOperationException("Welcome typography, preview, or alignment did not adapt (" + scenario + ").");

            foreach (var button in new[] { practice, settings })
            {
                var position = button.TransformToVisual(view).TransformPoint(new Point());
                if (button.ActualWidth <= 0 || button.ActualHeight <= 0 || position.X < 0 || position.Y < 0 ||
                    position.X + button.ActualWidth > view.ActualWidth + 1 ||
                    position.Y + button.ActualHeight > view.ActualHeight + 1)
                    throw new InvalidOperationException("A welcome action was clipped (" + scenario + ").");
            }
        }

        try
        {
            double narrowPreview = 0;
            double narrowFont = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                var size = sizes[i];
                AppWindow.Resize(new SizeInt32((int)(size.Width * scale), (int)(size.Height * scale)));
                await Task.Delay(150);
                shellRoot.UpdateLayout();
                CheckLayout(i == 0 ? "narrow" : "wide");
                if (i == 0)
                {
                    narrowPreview = preview.ActualHeight;
                    narrowFont = purpose.FontSize;
                }
                else if (preview.ActualHeight <= narrowPreview || purpose.FontSize <= narrowFont)
                    throw new InvalidOperationException("The wide welcome did not enlarge its preview and text.");
            }

            presenter.Maximize();
            await Task.Delay(150);
            shellRoot.UpdateLayout();
            CheckLayout("maximized");
        }
        finally
        {
            presenter.Restore();
            AppWindow.Resize(originalSize);
        }
    }

    private async Task VerifyTimeInputs()
    {
        var interval = snapshot.Fields.Single(field => field.Id == "interval");
        var duration = (NumberBox)FindFieldControl("interval")!;
        shellRoot.UpdateLayout();
        if (FindVisual(duration, "UpSpinButton") is not RepeatButton { ActualWidth: > 0 } increase ||
            FindVisual(duration, "DownSpinButton") is not RepeatButton { ActualWidth: > 0 } decrease)
            throw new InvalidOperationException("The duration input is missing its spin buttons.");
        var top = increase.TransformToVisual(duration).TransformPoint(new Point());
        var bottom = decrease.TransformToVisual(duration).TransformPoint(new Point());
        if (Math.Abs(top.X - bottom.X) > 1 || bottom.Y < top.Y + increase.ActualHeight)
            throw new InvalidOperationException("The duration spin buttons are not stacked vertically.");

        if (FindVisual(duration, "InputBox") is not TextBox editor ||
            FindVisual(duration, "UnitLabel") is not TextBlock unit)
            throw new InvalidOperationException("The duration editor or unit was not mounted.");
        VerifyRowCenter(duration);
        await VerifyInputInk(duration, editor, unit);
        if (!editor.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Unable to focus the duration editor.");
        await Task.Yield();
        editor.Select(editor.Text.Length, 0);
        await VerifyInputInk(duration, editor, unit);
        if (FindVisual(editor, "DeleteButton") is FrameworkElement { Visibility: Visibility.Visible } ||
            string.IsNullOrWhiteSpace(editor.Text))
            throw new InvalidOperationException("The duration value is obscured when the text field is focused.");
        int edited = interval.IntValue == interval.Maximum ? interval.IntValue - 1 : interval.IntValue + 1;
        editor.Text = edited.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CommitFocusedNumber();
        var saved = (await connection.SendAsync("load", 0)).Fields.Single(field => field.Id == "interval");
        if (saved.IntValue != edited)
            throw new InvalidOperationException("Editing the duration did not update settings.");
        duration.Text = "";
        if (duration.Value != edited)
            throw new InvalidOperationException("Clearing the duration did not restore its previous value.");
        duration.Value = interval.IntValue;

        var schedule = snapshot.Fields.Single(field => field.Id == "workSchedule");
        await Request("set", 0, schedule, true);
        var start = snapshot.Fields.Single(field => field.Id == "scheduleStart");
        var end = snapshot.Fields.Single(field => field.Id == "scheduleEnd");
        var clock = (TextBox)FindFieldControl(start.Id)!;
        var endClock = (TextBox)FindFieldControl(end.Id)!;
        shellRoot.UpdateLayout();
        if (clock.Text != FormatTime(start.IntValue) || !clock.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Unable to focus the work schedule time editor.");
        await Task.Yield();
        await VerifyInputInk(clock, clock);
        int minute = (start.IntValue + 1) % 60;
        clock.Text = FormatTime(start.IntValue / 60 * 60 + minute);
        await CommitFocusedEditor();
        var savedStart = (await connection.SendAsync("load", 0)).Fields.Single(field => field.Id == start.Id);
        if (savedStart.IntValue != start.IntValue / 60 * 60 + minute)
            throw new InvalidOperationException("Changing the minute did not preserve the hour.");
        await Request("set", 0, start, 22 * 60);
        await Request("set", 0, end, 6 * 60);
        if (nextDay?.Visibility != Visibility.Visible || FindFieldControl(end.Id) != endClock)
            throw new InvalidOperationException("The overnight badge is missing or rebuilding the time controls.");

        var weekdays = (VariableSizedWrapGrid)FindFieldControl("weekdays")!;
        var selected = weekdays.Children.OfType<ToggleButton>().First(day => day.IsChecked == true);
        var unselected = weekdays.Children.OfType<ToggleButton>().First(day => day.IsChecked == false);
        var oldTheme = shellRoot.RequestedTheme;
        shellRoot.RequestedTheme = ElementTheme.Dark;
        shellRoot.UpdateLayout();
        if (FindVisual(selected, "CheckMark")?.Opacity != 1 ||
            FindVisual(unselected, "CheckMark")?.Opacity != 0 ||
            FindVisual(selected, "Surface") is not Border { Background: SolidColorBrush selectedBrush } ||
            FindVisual(unselected, "Surface") is not Border { Background: SolidColorBrush unselectedBrush } ||
            selectedBrush.Color == unselectedBrush.Color)
            throw new InvalidOperationException("Selected weekdays lack distinct dark-mode colors and a check mark.");
        shellRoot.RequestedTheme = oldTheme;

        await Request("set", 0, start, start.IntValue);
        await Request("set", 0, end, end.IntValue);
        await Request("set", 0, schedule, schedule.IsOn);
    }

    private static void VerifyRowCenter(FrameworkElement control)
    {
        if (VisualTreeHelper.GetParent(control) is not Grid row || row.RowSpacing != 0)
            return;
        var label = row.Children.OfType<StackPanel>().First();
        double center = row.ActualHeight / 2;
        foreach (var element in new[] { label, control })
        {
            double top = element.TransformToVisual(row).TransformPoint(new Point()).Y;
            double offset = top + element.ActualHeight / 2 - center;
            if (Math.Abs(offset) > 1.5)
                throw new InvalidOperationException($"Settings row {AutomationProperties.GetAutomationId(control)} is {offset:F1} DIP off-center.");
        }
    }

    private async Task VerifyInputInk(FrameworkElement surface, TextBox editor, TextBlock? unit = null)
    {
        var theme = shellRoot.RequestedTheme;
        shellRoot.RequestedTheme = ElementTheme.Dark;
        shellRoot.UpdateLayout();
        try
        {
            var rendered = new RenderTargetBitmap();
            await rendered.RenderAsync(surface);
            var pixels = await rendered.GetPixelsAsync();
            using var reader = DataReader.FromBuffer(pixels);
            var bytes = new byte[pixels.Length];
            reader.ReadBytes(bytes);
            double xScale = rendered.PixelWidth / surface.ActualWidth;
            double yScale = rendered.PixelHeight / surface.ActualHeight;

            double InkCenter(FrameworkElement element)
            {
                double offset = element.TransformToVisual(surface).TransformPoint(new Point()).X;
                int left = Math.Max(2, (int)Math.Ceiling((offset + 3) * xScale));
                int right = Math.Min(rendered.PixelWidth - 2, (int)Math.Floor((offset + element.ActualWidth - 3) * xScale));
                int first = rendered.PixelHeight, last = -1;
                for (int row = (int)Math.Ceiling(3 * yScale); row < rendered.PixelHeight - 3 * yScale; row++)
                {
                    for (int column = left; column < right; column++)
                    {
                        int pixel = (row * rendered.PixelWidth + column) * 4;
                        if (bytes[pixel] < 170 || bytes[pixel + 1] < 170 || bytes[pixel + 2] < 170) continue;
                        first = Math.Min(first, row);
                        last = row;
                        break;
                    }
                }
                if (last < first) throw new InvalidOperationException("The editor's rendered text was not found.");
                return (first + last + 1) / (2 * yScale);
            }

            double digits = InkCenter(editor);
            if (Math.Abs(digits - surface.ActualHeight / 2) > 3 ||
                unit != null && Math.Abs(digits - InkCenter(unit)) > 3)
                throw new InvalidOperationException($"The rendered value is not vertically centered ({digits:F1} of {surface.ActualHeight:F1} DIP).");
        }
        finally
        {
            shellRoot.RequestedTheme = theme;
        }
    }

    private async Task VerifyWaitSettings()
    {
        var ask = snapshot.Fields.Single(field => field.Id == "ask");
        if (!ask.IsOn) await Request("set", 0, ask, true);
        var original = snapshot.Fields.Single(field => field.Id == "wait");
        var toggle = (ToggleSwitch)FindFieldControl("waitUnlimited")!;
        var neighbor = FindFieldControl("timeout");
        var wait = (NumberBox)FindFieldControl(original.Id)!;
        bool wasUnlimited = toggle.IsOn;

        async Task ToggleWait(bool unlimited)
        {
            toggle.IsOn = unlimited;
            await connection.DrainAsync();
            await Task.Yield();
        }

        if (wasUnlimited) await ToggleWait(false);
        const int edited = 53;
        wait.Value = edited;
        await connection.DrainAsync();
        await ToggleWait(true);
        if (wait.IsEnabled || wait.Value != edited ||
            !snapshot.Fields.Single(field => field.Id == "waitUnlimited").IsOn)
            throw new InvalidOperationException("Unlimited waiting did not disable the editor while preserving its value.");

        await ToggleWait(false);
        if (!wait.IsEnabled || wait.Value != edited || wait != FindFieldControl(original.Id) ||
            toggle != FindFieldControl("waitUnlimited") || neighbor != FindFieldControl("timeout"))
            throw new InvalidOperationException("Toggling unlimited waiting replaced neighboring controls or lost the timeout.");
        wait.Value = original.IntValue;
        await connection.DrainAsync();
        if (wasUnlimited) await ToggleWait(true);
        if (!ask.IsOn) await Request("set", 0, ask, false);
    }

    private async Task VerifySoundPreview(int page)
    {
        var start = snapshot.Fields.Single(field => field.Id == "startAudio");
        var end = snapshot.Fields.Single(field => field.Id == "endAudio");
        var interactive = snapshot.Fields.Single(field => field.Id == "interactive");
        var audioRow = FindFieldControl(start.Id);
        var nearbyToggle = FindFieldControl("soundStart");
        int playCount = 0;
        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool TestPlayback(string path)
        {
            Interlocked.Increment(ref playCount);
            started.TrySetResult(path);
            return finish.Task.GetAwaiter().GetResult();
        }

        Task playing = PlaySoundPreview(page, start, TestPlayback);
        try
        {
            string path = await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (!File.Exists(path))
                throw new InvalidOperationException("The default preview WAV is missing from the build.");
            await Task.WhenAll(PlaySoundPreview(page, start, TestPlayback),
                PlaySoundPreview(page, end, TestPlayback)).WaitAsync(TimeSpan.FromSeconds(3));

            var response = await Request("set", page, interactive, !interactive.IsOn).WaitAsync(TimeSpan.FromSeconds(3));
            if (playing.IsCompleted || playCount != 1 || response?.Fields.Single(field => field.Id == interactive.Id).IsOn != !interactive.IsOn)
                throw new InvalidOperationException("A playing preview blocked updates or a repeated click queued another preview.");
            await Request("set", page, interactive, interactive.IsOn);
        }
        finally
        {
            finish.TrySetResult(true);
            await playing;
        }

        await PlaySoundPreview(page, end, TestPlayback);
        if (playCount != 2 || audioRow != FindFieldControl(start.Id) || nearbyToggle != FindFieldControl("soundStart"))
            throw new InvalidOperationException("Preview playback rebuilt the settings page or prevented a later preview.");

        await PlaySoundPreview(page, end, _ => false);
        if (!status.IsOpen || status.Message != snapshot.SoundPlaybackFailed || nearbyToggle != FindFieldControl("soundStart"))
            throw new InvalidOperationException("A failed preview did not report the localized error in place.");
    }

    private async Task VerifyAppearancePage()
    {
        if (previewImage?.Source is not BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } first)
            throw new InvalidOperationException("The appearance page did not render an inline reminder preview.");
        var state = snapshot.Fields.Single(field => field.Id == "previewState");
        await Request("set", 2, state, state.StringValue == "0" ? "1" : "0");
        if (previewImage?.Source is not BitmapImage { PixelWidth: > 0 } changed || changed == first)
            throw new InvalidOperationException("The inline reminder preview did not refresh on state change.");
        var layout = snapshot.Fields.Single(field => field.Id == "layout");
        var previewTheme = snapshot.Fields.Single(field => field.Id == "previewTheme");
        await Request("set", 2, previewTheme, "Dark");
        var text = snapshot.Fields.Single(field => field.Id == "reminderText");
        await Request("set", 2, text, "ProjectEye layout smoke text");
        var beforeSave = previewImage?.Source;
        var imageBeforeSave = (await Request("preview", 2))?.Preview;
        var display = snapshot.Fields.Single(field => field.Id == "display").StringValue;
        var theme = snapshot.Fields.Single(field => field.Id == "previewTheme").StringValue;
        var selectedState = snapshot.Fields.Single(field => field.Id == "previewState").StringValue;
        var revision = snapshot.LayoutRevision;
        var watching = OpenLayoutEditor(2, layout);
        await watching.WaitAsync(TimeSpan.FromSeconds(10));
        var imageAfterSave = (await Request("preview", 2))?.Preview;
        if (string.IsNullOrEmpty(imageAfterSave) || imageAfterSave == imageBeforeSave || snapshot.LayoutRevision == revision || previewImage?.Source is not BitmapImage { PixelWidth: > 0 } updated ||
            updated == beforeSave || snapshot.Fields.Single(field => field.Id == "display").StringValue != display ||
            snapshot.Fields.Single(field => field.Id == "previewTheme").StringValue != theme ||
            snapshot.Fields.Single(field => field.Id == "previewState").StringValue != selectedState ||
            snapshot.Fields.Single(field => field.Id == "reminderText").StringValue != "ProjectEye layout smoke text")
            throw new InvalidOperationException("Saving the designer did not refresh the same reminder preview and preserve its settings.");
        await Request("set", 2, text, text.StringValue);
        await Request("set", 2, previewTheme, previewTheme.StringValue);
        await Request("set", 2, state, state.StringValue);

        if (AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter presenter)
            throw new InvalidOperationException("Expected a resizable settings window.");
        var originalSize = AppWindow.Size;
        try
        {
            foreach (bool maximized in new[] { false, true })
            {
                if (maximized) presenter.Maximize();
                else AppWindow.Resize(new SizeInt32(720, 580));
                await Task.Delay(120);
                shellRoot.UpdateLayout();

                var bodyOrigin = pageBody.TransformToVisual(scroll).TransformPoint(new Point());
                if (Math.Abs(bodyOrigin.X) > 1 || pageBody.ActualWidth > scroll.ActualWidth + 1)
                    throw new InvalidOperationException($"The settings page shifted or overflowed (maximized: {maximized}).");
                foreach (string id in new[] { "animation", "display", "previewTheme", "previewState", "preview", "layout" })
                {
                    var control = FindFieldControl(id)!;
                    var position = control.TransformToVisual(scroll).TransformPoint(new Point());
                    if (position.X < 0 || control.ActualWidth <= 0 || position.X + control.ActualWidth > scroll.ActualWidth + 1)
                        throw new InvalidOperationException($"The {id} control is clipped (maximized: {maximized}).");
                }
            }
        }
        finally
        {
            presenter.Restore();
            AppWindow.Resize(originalSize);
        }
    }

    private async Task VerifyShellBackgrounds()
    {
        var originalSize = AppWindow.Size;
        var originalTheme = shellRoot.RequestedTheme;
        double scale = shellRoot.XamlRoot.RasterizationScale;
        var sizes = new[] { new SizeInt32(720, 580), new SizeInt32(1080, 710) };
        try
        {
            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                shellRoot.RequestedTheme = theme;
                double firstWidth = 0;
                foreach (var size in sizes)
                {
                    AppWindow.Resize(new SizeInt32((int)(size.Width * scale), (int)(size.Height * scale)));
                    await Task.Delay(100);
                    shellRoot.UpdateLayout();
                    var origin = contentSurface.TransformToVisual(shellRoot).TransformPoint(new Point());
                    var pane = (SolidColorBrush)shellRoot.Background;
                    var content = (SolidColorBrush)contentSurface.Background;
                    if (theme == ElementTheme.Dark && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast &&
                        (pane.Color != Color.FromArgb(255, 0x1A, 0x21, 0x28) ||
                         content.Color != Color.FromArgb(255, 0x14, 0x18, 0x1D)))
                        throw new InvalidOperationException("The settings shell did not use the graphite palette.");

                    var rendered = new RenderTargetBitmap();
                    await rendered.RenderAsync(shellRoot, 0, 320);
                    var pixels = await rendered.GetPixelsAsync();
                    using var reader = DataReader.FromBuffer(pixels);
                    var bytes = new byte[pixels.Length];
                    reader.ReadBytes(bytes);

                    Color Sample(double x, double y)
                    {
                        int column = Math.Clamp((int)(x * rendered.PixelWidth / shellRoot.ActualWidth),
                            0, rendered.PixelWidth - 1);
                        int row = Math.Clamp((int)(y * rendered.PixelHeight / shellRoot.ActualHeight),
                            0, rendered.PixelHeight - 1);
                        int offset = (row * rendered.PixelWidth + column) * 4;
                        return Color.FromArgb(bytes[offset + 3], bytes[offset + 2], bytes[offset + 1], bytes[offset]);
                    }

                    var leftPixel = Sample(10, shellRoot.ActualHeight - 16);
                    var rightPixel = Sample(origin.X + contentSurface.ActualWidth - 28, origin.Y + 10);
                    if (pane.Color.A != 255 || content.Color.A != 255 ||
                        !Matches(leftPixel, pane.Color) || !Matches(rightPixel, content.Color))
                    {
                        throw new InvalidOperationException($"Incomplete WinUI {theme} background at {size.Width}: " +
                            $"pane {pane.Color}/{leftPixel}; content {content.Color}/{rightPixel}.");
                    }
                    if (firstWidth != 0 && shellRoot.ActualWidth <= firstWidth)
                    {
                        throw new InvalidOperationException("The WinUI background did not follow the enlarged window.");
                    }
                    firstWidth = shellRoot.ActualWidth;
                }
                if (navigation.DisplayMode == NavigationViewDisplayMode.Expanded)
                {
                    if (navigation.MenuItems[0] is not NavigationViewItem { ActualWidth: > 0 } item)
                        throw new InvalidOperationException("The expanded settings sidebar did not lay out its navigation items.");
                    if (FindVisual(item, "SelectionIndicator") is not Microsoft.UI.Xaml.Shapes.Rectangle
                        { Fill: SolidColorBrush { Color.A: 0 } })
                        throw new InvalidOperationException("The sidebar's animated selection indicator is still visible.");
                }
            }
        }
        finally
        {
            shellRoot.RequestedTheme = originalTheme;
            AppWindow.Resize(originalSize);
        }
    }

    private static FrameworkElement? FindVisual(DependencyObject parent, string name)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (FindVisual(child, name) is { } match) return match;
        }
        return null;
    }

    private static bool Matches(Color pixel, Color color) =>
        pixel.A == 255 && Math.Abs(pixel.R - color.R) <= 2 &&
        Math.Abs(pixel.G - color.G) <= 2 && Math.Abs(pixel.B - color.B) <= 2;

    private async Task<SettingsSnapshot?> Request(string operation, int page, SettingField? field = null, object? value = null)
    {
        try
        {
            var response = await connection.SendAsync(operation, page, field?.Id, value);
            if (closed) return null;
            if (operation == "layoutStatus") return response;
            if (selectedPage != page) return null;
            if (operation is "preview" or "welcomePreview" or "statisticsTimeline") return response;
            if (response.QuickStartProgress is { } progress)
            {
                updateQuickStart?.Invoke(progress);
                return response;
            }

            bool refreshPreview = false;
            if (response.Pages.Length != 0)
            {
                bool samePage = snapshot.Page == response.Page;
                bool layoutChanged = page == 2 && snapshot.LayoutRevision != response.LayoutRevision;
                bool rebuild = operation is "load" or "statisticsPeriod" or "statisticsSelectDate" || !samePage || field?.Kind is "audio" or "image" or "hotkey" ||
                    field?.Id is "display" or "previewTheme" ||
                    !snapshot.Pages.SequenceEqual(response.Pages) || snapshot.Dark != response.Dark ||
                    !snapshot.Fields.Select(LayoutKey).SequenceEqual(response.Fields.Select(LayoutKey));
                var oldPages = snapshot.Pages;
                snapshot = response;
                if (!oldPages.SequenceEqual(snapshot.Pages)) UpdateNavigation();
                shellRoot.RequestedTheme = snapshot.Dark ? ElementTheme.Dark : ElementTheme.Light;
                ApplySettingsTitleBar(snapshot.Dark);
                if (rebuild) RenderPage(!samePage || operation == "load");
                else
                {
                    UpdateDependentControls();
                    if (layoutChanged && updateReminderText != null)
                        updateReminderText(snapshot.Fields.Single(item => item.Id == "reminderText").StringValue);
                }
                refreshPreview = previewImage != null &&
                    (rebuild || layoutChanged || operation == "retry" || field?.Id is "previewState" or "reminderText" or "theme");
            }
            ShowStatus(response);
            if (refreshPreview) await RefreshInlinePreview(page);
            return response;
        }
        catch (Exception error) when (IsConnectionError(error))
        {
            ShowConnectionError();
            return null;
        }
    }

    private void ApplySettingsTitleBar(bool dark)
    {
        if (!Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()) return;
        var bar = AppWindow.TitleBar;
        bool graphite = dark && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        Color? background = graphite ? Color.FromArgb(255, 0x14, 0x18, 0x1D) : null;
        Color? text = graphite ? Color.FromArgb(255, 0xF0, 0xF4, 0xF7) : null;
        bar.BackgroundColor = bar.InactiveBackgroundColor = bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = background;
        bar.ForegroundColor = bar.ButtonForegroundColor = text;
        bar.InactiveForegroundColor = bar.ButtonInactiveForegroundColor =
            graphite ? Color.FromArgb(255, 0xAC, 0xBB, 0xC9) : null;
        bar.ButtonHoverBackgroundColor = graphite ? Color.FromArgb(255, 0x29, 0x36, 0x40) : null;
        bar.ButtonPressedBackgroundColor = graphite ? Color.FromArgb(255, 0x27, 0x45, 0x5B) : null;
        bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = text;
    }

    private static bool IsConnectionError(Exception error) =>
        error is IOException or TimeoutException or ObjectDisposedException or OperationCanceledException or System.Text.Json.JsonException;

    private static string LayoutKey(SettingField f) => string.Join("\n", f.Id, f.Group, f.Title, f.Hint,
        f.Choices == null ? "" : string.Join("\n", f.Choices.Select(choice => choice.Id + "=" + choice.Title)));

    private void ShowConnectionError()
    {
        if (closed) return;
        status.ActionButton = null;
        status.Severity = InfoBarSeverity.Error;
        status.Message = "Project Eye · Settings connection closed / 设置连接已断开";
        status.IsOpen = true;
        statisticsBackdrop.Visibility = Visibility.Collapsed;
        previewImage = null;
        nextDay = null;
        editorCommits.Clear();
        fieldControls.Clear();
        pageBody.Children.Clear();
    }

    private void ShowStatus(SettingsSnapshot response)
    {
        string? message = response.Error ?? response.Notice;
        status.Message = message ?? "";
        status.Severity = response.Error != null ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        retry.Content = snapshot.Retry;
        status.ActionButton = response.CanRetry ? retry : null;
        status.IsOpen = message != null;
    }

    private void UpdateNavigation()
    {
        rebuilding = true;
        navigation.MenuItems.Clear();
        for (int index = 0; index < snapshot.Pages.Length; index++)
        {
            var item = new NavigationViewItem
            {
                Content = snapshot.Pages[index],
                Tag = index,
                Icon = new FontIcon { Glyph = Icons[index] }
            };
            AutomationProperties.SetAutomationId(item, "section-" + index);
            navigation.MenuItems.Add(item);
        }
        navigation.SelectedItem = navigation.MenuItems[selectedPage];
        rebuilding = false;
    }

    private void UpdateDependentControls()
    {
        if (FindFieldControl("compact") is ToggleSwitch corner)
        {
            corner.IsOn = snapshot.Fields.Single(field => field.Id == "compact").IsOn;
        }
        if (FindFieldControl("wait") is NumberBox wait)
        {
            wait.IsEnabled = snapshot.Fields.Single(field => field.Id == "wait").Enabled;
        }
        if (nextDay != null)
        {
            nextDay.Visibility = snapshot.Fields.Single(field => field.Id == "scheduleEnd").IsNextDay
                ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void RenderPage(bool goToTop)
    {
        rebuilding = true;
        updateReminderText = null;
        previewImage = null;
        nextDay = null;
        editorCommits.Clear();
        fieldControls.Clear();
        pageBody.Children.Clear();
        statisticsBackdrop.Visibility = snapshot.Statistics == null ? Visibility.Collapsed : Visibility.Visible;
        pageBody.Children.Add(new TextBlock
        {
            Text = snapshot.Pages[snapshot.Page], FontSize = 32,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12)
        });
        if (snapshot.Welcome is { } guide)
        {
            var welcome = new Button { Name = "ReopenWelcome", Content = guide.Title };
            welcome.Click += async (_, _) => await ShowWelcome(guide);
            pageBody.Children.Add(welcome);
        }
        if (snapshot.Statistics is { } statistics) RenderStatistics(statistics);
        foreach (var group in snapshot.Fields.GroupBy(field => field.Group))
        {
            pageBody.Children.Add(new TextBlock
            {
                Text = group.Key, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(2, 16, 0, 3), TextWrapping = TextWrapping.Wrap
            });
            var rows = new StackPanel();
            foreach (var field in group)
            {
                if (field.Id is "scheduleEnd" or "layout") continue;
                if (rows.Children.Count != 0)
                {
                    rows.Children.Add(new Border { Style = (Style)Application.Current.Resources["SettingsRowDividerStyle"] });
                }
                rows.Children.Add(field.Id == "scheduleStart"
                    ? MakeScheduleRow(field, group.Single(item => item.Id == "scheduleEnd"), snapshot.Page)
                    : field.Kind == "preview" ? MakePreviewRow(field, snapshot.Page) : MakeRow(field, snapshot.Page));
            }
            pageBody.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["SettingsCardStyle"],
                Child = rows
            });
        }
        UpdateDependentControls();
        if (goToTop) scroll.ChangeView(null, 0, null, disableAnimation: true);
        rebuilding = false;
    }

    private async Task ShowWelcome(WelcomeInfo guide)
    {
        if (welcomeView != null) return;

        var view = new Grid { Name = "WelcomeView", Background = shellRoot.Background };
        var column = new Grid { Name = "WelcomeColumn" };
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        view.Children.Add(column);
        welcomeView = view;

        var body = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
        var heading = new TextBlock
        {
            Text = guide.Heading, FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        body.Children.Add(heading);
        var purpose = new TextBlock { Name = "WelcomePurpose", Text = guide.Purpose, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(purpose);
        var example = new TextBlock { Text = guide.Example, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(example);
        var hint = new TextBlock
        {
            Text = guide.SettingsHint, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["SettingsHintStyle"]
        };
        body.Children.Add(hint);

        var mode = new RadioButtons
        {
            Name = "WelcomePreviewMode", Header = guide.PreviewTitle, MaxColumns = 2,
            SelectedIndex = -1
        };
        mode.Items.Add(guide.FullScreen);
        mode.Items.Add(guide.Compact);
        mode.SelectedIndex = snapshot.Fields.Single(item => item.Id == "compact").IsOn ? 1 : 0;
        var demonstration = new StackPanel { Spacing = 8 };
        Grid.SetRow(demonstration, 1);
        column.Children.Add(demonstration);
        demonstration.Children.Add(mode);

        var previewImage = new Image { Name = "WelcomePreviewImage", Stretch = Stretch.Uniform };
        var previewError = new TextBlock
        {
            Text = guide.PreviewUnavailable, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12), Visibility = Visibility.Collapsed
        };
        var preview = new Grid { Name = "WelcomePreviewFrame", Height = 160 };
        preview.Children.Add(previewImage);
        preview.Children.Add(previewError);
        demonstration.Children.Add(new Border
        {
            Style = (Style)Application.Current.Resources["SettingsCardStyle"], Child = preview
        });

        var feedback = new TextBlock
        {
            Name = "WelcomePracticeFeedback", TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        var practice = new Button
        {
            Name = "WelcomePractice", Content = guide.Practice, HorizontalAlignment = HorizontalAlignment.Center
        };
        practice.Click += async (_, _) =>
        {
            practice.IsEnabled = false;
            var response = await Request("quickStartTrial", 0, value: mode.SelectedIndex == 1);
            if (response?.QuickStartProgress == null) practice.IsEnabled = true;
        };
        demonstration.Children.Add(practice);
        demonstration.Children.Add(feedback);

        var scroller = new ScrollViewer
        {
            Name = "WelcomeIntroduction", Content = body, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        column.Children.Add(scroller);

        var footer = new Grid();
        Grid.SetRow(footer, 2);
        column.Children.Add(footer);
        var settings = new Button
        {
            Name = "WelcomeSettings", Content = guide.Confirm, HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"]
        };
        footer.Children.Add(settings);

        void ArrangeWelcome(double width, double height)
        {
            var layout = new WelcomeLayout(width, height);
            column.MaxWidth = layout.ColumnWidth;
            column.MaxHeight = layout.ColumnHeight;
            column.VerticalAlignment = layout.Spacious ? VerticalAlignment.Center : VerticalAlignment.Stretch;
            scroller.Margin = new Thickness(layout.Padding, 8, layout.Padding, 8);
            demonstration.Padding = new Thickness(layout.Padding, 0, layout.Padding, 0);
            footer.Padding = new Thickness(layout.Padding, 8, layout.Padding, 12);
            heading.FontSize = layout.HeadingSize;
            purpose.FontSize = layout.BodySize;
            example.FontSize = layout.DetailSize;
            hint.FontSize = feedback.FontSize = layout.DetailSize;
            preview.Height = layout.PreviewHeight;
            mode.MaxColumns = width < 440 ? 1 : 2;
            practice.FontSize = settings.FontSize = layout.DetailSize;
        }

        ArrangeWelcome(shellRoot.ActualWidth, shellRoot.ActualHeight);
        view.SizeChanged += (_, args) => ArrangeWelcome(args.NewSize.Width, args.NewSize.Height);

        async Task Leave()
        {
            settings.IsEnabled = false;
            var response = await Request("quickStartFinish", 0);
            if (closed || welcomeView != view) return;
            if (response == null || response.Error != null)
            {
                settings.IsEnabled = true;
                feedback.Text = response?.Error ?? guide.PreviewUnavailable;
                feedback.Visibility = Visibility.Visible;
                return;
            }
            quickStartTimer.Stop();
            updateQuickStart = null;
            welcomeView = null;
            shellRoot.Children.Remove(view);
            navigation.Visibility = Visibility.Visible;
            scroll.ChangeView(null, 0, null, disableAnimation: true);
        }

        async Task LoadPreview()
        {
            int request = ++welcomePreviewRequest;
            bool IsCurrent() => !closed && welcomeView == view && request == welcomePreviewRequest;
            previewImage.Source = null;
            previewError.Visibility = Visibility.Collapsed;
            bool compact = mode.SelectedIndex == 1;
            AutomationProperties.SetName(previewImage, compact ? guide.Compact : guide.FullScreen);
            var response = await Request("welcomePreview", 0, value: compact);
            if (!IsCurrent()) return;
            if (response?.Preview == null)
            {
                previewError.Visibility = Visibility.Visible;
                return;
            }

            var bitmap = await DecodePreview(response.Preview);
            if (IsCurrent()) previewImage.Source = bitmap;
        }

        updateQuickStart = progress =>
        {
            practice.IsEnabled = progress.State != "Open";
            string message = progress.Feedback ?? "";
            if (feedback.Text != message)
            {
                feedback.Text = message;
                FrameworkElementAutomationPeer.FromElement(feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
            feedback.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        };
        updateQuickStart(guide.Progress);
        settings.Click += async (_, _) => await Leave();
        mode.SelectionChanged += async (_, _) => await LoadPreview();

        navigation.Visibility = Visibility.Collapsed;
        shellRoot.Children.Add(view);
        quickStartTimer.Start();
        await LoadPreview();
    }

    private async Task RefreshQuickStartStatus()
    {
        if (selectedPage != 0 || refreshingQuickStart || welcomeView == null) return;
        refreshingQuickStart = true;
        try
        {
            await Request("quickStartStatus", 0);
        }
        finally
        {
            refreshingQuickStart = false;
        }
    }

    private UIElement MakePreviewRow(SettingField field, int page)
    {
        var row = new StackPanel { Padding = new Thickness(16, 10, 16, 12), Spacing = 10 };
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = field.Title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        });
        var layout = MountControl(snapshot.Fields.Single(item => item.Id == "layout"), page);
        Grid.SetColumn(layout, 1);
        header.Children.Add(layout);
        row.Children.Add(header);
        row.Children.Add(MountControl(field, page));
        return row;
    }

    private Grid MakeScheduleRow(SettingField start, SettingField end, int page)
    {
        var row = new Grid { Padding = new Thickness(16, 6, 16, 6), ColumnSpacing = 12, MinHeight = 50 };
        for (int i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });

        StackPanel MakeTime(SettingField field)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = field.Title, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(MountControl(field, page));
            return panel;
        }

        var startPanel = MakeTime(start);
        var endPanel = MakeTime(end);
        var separator = new TextBlock
        {
            Text = "—", VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["SettingsHintStyle"]
        };
        nextDay = new TextBlock
        {
            Text = snapshot.NextDay, VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["SettingsHintStyle"]
        };
        endPanel.Children.Add(nextDay);
        row.Children.Add(startPanel);
        row.Children.Add(separator);
        row.Children.Add(endPanel);
        Grid.SetColumn(separator, 1);
        Grid.SetColumn(endPanel, 2);
        row.SizeChanged += (_, args) =>
        {
            bool stacked = args.NewSize.Width < 480;
            SetRowLayout(row, stacked);
            Grid.SetColumnSpan(startPanel, stacked ? 3 : 1);
            separator.Visibility = stacked ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(endPanel, stacked ? 0 : 2);
            Grid.SetColumnSpan(endPanel, stacked ? 3 : 1);
            Grid.SetRow(endPanel, stacked ? 1 : 0);
        };
        return row;
    }

    private UIElement MakeRow(SettingField field, int page)
    {
        var row = new Grid
        {
            ColumnSpacing = 18,
            Padding = new Thickness(field.IsSubSetting ? 32 : 16, 6, 16, 6),
            MinHeight = string.IsNullOrWhiteSpace(field.Hint) ? 48 : 58
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        label.Children.Add(new TextBlock { Text = field.Title, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (!string.IsNullOrWhiteSpace(field.Hint))
        {
            label.Children.Add(new TextBlock
            {
                Text = field.Hint,
                Style = (Style)Application.Current.Resources["SettingsHintStyle"]
            });
        }
        row.RowDefinitions.Add(new RowDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        row.Children.Add(label);
        var control = MountControl(field, page);
        row.Children.Add(control);
        void PlaceControl(bool stacked)
        {
            SetRowLayout(row, stacked);
            Grid.SetRow(control, stacked ? 1 : 0);
            Grid.SetColumn(control, stacked ? 0 : 1);
            Grid.SetColumnSpan(control, stacked ? 2 : 1);
            Grid.SetColumnSpan(label, stacked ? 2 : 1);
        }
        bool fullWidth = field.Kind == "days";
        PlaceControl(fullWidth);
        if (!fullWidth)
        {
            int stackBelow = field.Kind is "time" or "audio" or "image" ? 560 : 420;
            row.SizeChanged += (_, args) => PlaceControl(args.NewSize.Width < stackBelow);
        }

        return row;
    }

    private static void SetRowLayout(Grid row, bool stacked)
    {
        row.RowDefinitions[0].Height = stacked ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        row.RowDefinitions[1].Height = stacked ? GridLength.Auto : new GridLength(0);
        row.RowSpacing = stacked ? 8 : 0;
    }

    private FrameworkElement MountControl(SettingField field, int page)
    {
        var control = MakeControl(field, page);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is Control interactive) interactive.IsEnabled = field.Enabled;
        AutomationProperties.SetName(control, string.IsNullOrEmpty(field.Unit) ? field.Title : $"{field.Title} ({field.Unit})");
        AutomationProperties.SetAutomationId(control, field.Id);
        fieldControls.Add(field.Id, control);
        return control;
    }

    private FrameworkElement MakeControl(SettingField field, int page)
    {
        async Task Set(object value)
        {
            if (!rebuilding) await Request("set", page, field, value);
        }

        switch (field.Kind)
        {
            case "toggle":
                var toggle = new ToggleSwitch { IsOn = field.IsOn, OnContent = "", OffContent = "", MinWidth = 0 };
                toggle.Toggled += async (_, _) =>
                {
                    if (field.Id != "compact" || snapshot.Fields.Single(item => item.Id == "compact").IsOn != toggle.IsOn)
                        await Set(toggle.IsOn);
                };
                return toggle;
            case "number":
                return NumberControl(field, Set);
            case "days":
                return WeekdayControls(field, Set);
            case "time":
                return ClockControl(field, Set);
            case "choice":
                var combo = new ComboBox { MinWidth = 180, MaxWidth = 240, ItemsSource = field.Choices };
                string selected = field.StringValue;
                combo.SelectedItem = field.Choices?.FirstOrDefault(choice => choice.Id == selected);
                combo.SelectionChanged += async (_, _) =>
                {
                    if (combo.SelectedItem is SettingChoice choice && choice.Id != selected)
                    {
                        selected = choice.Id;
                        await Set(selected);
                    }
                };
                return combo;
            case "text":
            case "multiline":
                bool multiline = field.Kind == "multiline";
                var input = new TextBox { Width = 230, Text = field.StringValue, MaxLength = 8192,
                    AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
                if (multiline) input.MinHeight = 68;
                string previousText = input.Text;
                if (field.Id == "reminderText") updateReminderText = text => input.Text = previousText = text;
                async Task Commit()
                {
                    if (input.Text == previousText) return;
                    previousText = input.Text;
                    await Set(previousText);
                }
                TrackEditorCommit(input, Commit);
                return input;
            case "audio":
            case "image":
                return FileControls(field, page);
            case "process":
                return ProcessInput(field, page);
            case "hotkey":
                return ShortcutControl(field, Set);
            case "action":
                var button = new Button { Content = field.ActionLabel };
                if (field.Id == "layout") button.Click += async (_, _) => await OpenLayoutEditor(page, field);
                else button.Click += async (_, _) => await Request("action", page, field);
                return button;
            case "preview":
                previewImage = new Image { Stretch = Stretch.Uniform, MaxHeight = 320 };
                return previewImage;
            default:
                return new TextBlock { Text = field.StringValue };
        }
    }

    private static FrameworkElement WeekdayControls(SettingField field, Func<object, Task> set)
    {
        var days = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 7 };
        var selected = field.Value.EnumerateArray().Select(value => value.GetBoolean()).ToArray();
        foreach (var day in field.Choices ?? [])
        {
            int index = int.Parse(day.Id, System.Globalization.CultureInfo.InvariantCulture);
            var toggle = new ToggleButton
            {
                Style = (Style)Application.Current.Resources["SettingsWeekdayStyle"],
                Content = day.Title, IsChecked = selected[index], Margin = new Thickness(0, 0, 6, 6)
            };
            toggle.Click += async (_, _) => await set(new { Index = index, Selected = toggle.IsChecked == true });
            days.Children.Add(toggle);
        }
        return days;
    }

    private static NumberBox NumberControl(SettingField field, Func<object, Task> set)
    {
        int current = Math.Clamp(field.IntValue, field.Minimum, field.Maximum);
        var input = new NumberBox
        {
            Width = 92,
            Tag = field.Unit,
            Style = (Style)Application.Current.Resources["SettingsNumberBoxStyle"],
            Minimum = field.Minimum,
            Maximum = field.Maximum,
            SmallChange = 1,
            Value = current,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
            NumberFormatter = new DecimalFormatter { IntegerDigits = 1, FractionDigits = 0 }
        };
        input.GotFocus += (_, _) => VisualStateManager.GoToState(input, "EditorFocused", false);
        input.LostFocus += (_, _) => VisualStateManager.GoToState(input, "EditorNormal", false);
        input.ValueChanged += async (_, args) =>
        {
            double value = args.NewValue;
            if (!double.IsFinite(value) || value != Math.Truncate(value))
            {
                input.Value = current;
                return;
            }
            if (value == current) return;
            current = (int)value;
            await set(current);
        };
        return input;
    }

    private void TrackEditorCommit(TextBox input, Func<Task> commit)
    {
        editorCommits.Add(input, commit);
        input.LostFocus += async (_, _) => await commit();
    }

    private TextBox ClockControl(SettingField field, Func<object, Task> set)
    {
        int current = field.IntValue;
        var input = new TextBox
        {
            Width = 82,
            Style = (Style)Application.Current.Resources["SettingsCompactEditorStyle"],
            Text = FormatTime(current)
        };

        bool TryGetTime(out int minutes)
        {
            minutes = 0;
            if (!TimeSpan.TryParseExact(input.Text.Trim(), [@"h\:mm", @"hh\:mm"], CultureInfo.InvariantCulture, out var time))
                return false;
            minutes = (int)time.TotalMinutes;
            return true;
        }

        async Task Save(int minutes)
        {
            input.Text = FormatTime(minutes);
            if (minutes == current) return;
            current = minutes;
            await set(current);
        }

        Task Commit() => Save(TryGetTime(out int minutes) ? minutes : current);

        TrackEditorCommit(input, Commit);
        input.PreviewKeyDown += async (_, args) =>
        {
            switch (args.Key)
            {
                case VirtualKey.Enter:
                    args.Handled = true;
                    await Commit();
                    break;
                case VirtualKey.Escape:
                    args.Handled = true;
                    input.Text = FormatTime(current);
                    break;
                case VirtualKey.Up:
                case VirtualKey.Down:
                    args.Handled = true;
                    int colon = input.Text.IndexOf(':');
                    bool hoursActive = colon < 0 || input.SelectionStart <= colon;
                    int direction = args.Key == VirtualKey.Up ? 1 : -1;
                    int value = TryGetTime(out int entered) ? entered : current;
                    int hours = value / 60;
                    int minutes = value % 60;
                    if (hoursActive) hours = Math.Clamp(hours + direction, 0, 23);
                    else minutes = Math.Clamp(minutes + direction, 0, 59);
                    var save = Save(hours * 60 + minutes);
                    input.Select(hoursActive ? 0 : 3, 2);
                    await save;
                    break;
            }
        };
        return input;
    }

    private static string FormatTime(int minutes) => FormattableString.Invariant($"{minutes / 60:D2}:{minutes % 60:D2}");

    private FrameworkElement FileControls(SettingField field, int page)
    {
        bool sound = field.Kind == "audio";
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var choose = new Button { Content = string.IsNullOrEmpty(field.StringValue)
            ? (sound ? snapshot.ChooseAudio : snapshot.ChooseImage) : Path.GetFileName(field.StringValue), MaxWidth = 165 };
        ToolTipService.SetToolTip(choose, string.IsNullOrEmpty(field.StringValue) ? choose.Content : field.StringValue);
        choose.Click += async (_, _) =>
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (string extension in sound ? new[] { ".wav" } : new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" })
                picker.FileTypeFilter.Add(extension);
            var file = await picker.PickSingleFileAsync();
            if (file != null) await Request("set", page, field, file.Path);
        };
        panel.Children.Add(choose);
        if (sound)
        {
            var play = new Button { Content = snapshot.Play };
            play.Click += async (_, _) => await PlaySoundPreview(page, field);
            panel.Children.Add(play);
        }
        var reset = new Button { Content = snapshot.Restore, IsEnabled = field.StringValue.Length > 0 };
        reset.Click += async (_, _) => await Request("set", page, field, "");
        panel.Children.Add(reset);
        return panel;
    }

    private async Task PlaySoundPreview(int page, SettingField field, Func<string, bool>? play = null)
    {
        if (closed || soundPreviewPlaying) return;
        soundPreviewPlaying = true;
        try
        {
            string path = field.StringValue.Length == 0
                ? Path.Combine(AppContext.BaseDirectory, "relentless.wav") : field.StringValue;
            bool played = await Task.Run(() => (play ?? PlayWaveFile)(path));
            if (!played && !closed && selectedPage == page)
                ShowStatus(new SettingsSnapshot { Notice = snapshot.SoundPlaybackFailed });
        }
        finally
        {
            soundPreviewPlaying = false;
        }
    }

    private static bool PlayWaveFile(string path)
    {
        const uint fileName = 0x00020000;
        const uint noDefaultSound = 0x00000002;
        return File.Exists(path) && PlaySound(path, IntPtr.Zero, fileName | noDefaultSound);
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string path, IntPtr module, uint flags);

    private FrameworkElement ProcessInput(SettingField field, int page)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var input = new TextBox { Width = 170, MaxLength = 128 };
        var add = new Button { Content = snapshot.Add };
        add.Click += async (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(input.Text)) await Request("action", page, field, input.Text);
        };
        panel.Children.Add(input);
        panel.Children.Add(add);
        return panel;
    }

    private FrameworkElement ShortcutControl(SettingField field, Func<object, Task> set)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var capture = new Button { Content = field.StringValue.Length == 0 ? snapshot.Empty : field.StringValue };
        bool listening = false;
        capture.Click += (_, _) => { listening = true; capture.Content = snapshot.ShortcutPrompt; };
        capture.LostFocus += (_, _) => { listening = false; capture.Content = field.StringValue.Length == 0 ? snapshot.Empty : field.StringValue; };
        capture.PreviewKeyDown += async (_, args) =>
        {
            if (!listening || args.Key is VirtualKey.Tab or VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu ||
                args.Key is VirtualKey.LeftWindows or VirtualKey.RightWindows) return;
            args.Handled = true;
            listening = false;
            int modifiers = 0;
            if (IsDown(VirtualKey.Menu)) modifiers |= 1;
            if (IsDown(VirtualKey.Control)) modifiers |= 2;
            if (IsDown(VirtualKey.Shift)) modifiers |= 4;
            await set(new { Key = (int)args.Key, Modifiers = modifiers });
        };
        var clear = new Button { Content = snapshot.Remove, IsEnabled = field.StringValue.Length != 0 };
        clear.Click += async (_, _) => await set("");
        panel.Children.Add(capture);
        panel.Children.Add(clear);
        return panel;
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private async Task OpenLayoutEditor(int page, SettingField field)
    {
        if (await Request("action", page, field) is not { IsLayoutEditorOpen: true } || watchingLayout) return;
        watchingLayout = true;
        try
        {
            while (!closed)
            {
                await Task.Delay(300);
                if (closed) break;
                var state = await Request("layoutStatus", page);
                if (state == null) break;
                if (selectedPage == page && state.LayoutRevision != snapshot.LayoutRevision)
                {
                    await CommitFocusedEditor();
                    await Request("refreshLayout", page);
                }
                if (!state.IsLayoutEditorOpen) break;
            }
        }
        finally
        {
            watchingLayout = false;
        }
    }

    private async Task RefreshInlinePreview(int page)
    {
        var target = previewImage;
        int request = ++previewRequest;
        bool IsCurrent() => !closed && selectedPage == page && request == previewRequest && target == previewImage;
        var result = await Request("preview", page);
        if (target == null || result == null || !IsCurrent()) return;
        if (result.Preview == null)
        {
            if (result.Error != null) ShowStatus(result);
            return;
        }

        var bitmap = await DecodePreview(result.Preview);
        if (IsCurrent()) target.Source = bitmap;
    }

    private static async Task<BitmapImage> DecodePreview(string preview)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(Convert.FromBase64String(preview));
            await writer.StoreAsync();
            await writer.FlushAsync();
        }
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
}
