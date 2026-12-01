using System.IO;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace ProjectEye.Settings;

internal sealed class SettingsWindow : Window
{
    private static readonly string[] Icons = ["\uE823", "\uE917", "\uE790", "\uE765", "\uE713", "\uE946"];
    private readonly SettingsConnection connection;
    private readonly bool smokeTest;
    private Func<Task>? commitFocusedText;
    private bool closeAfterSaving;
    private readonly NavigationView navigation;
    private readonly StackPanel pageBody;
    private readonly InfoBar status;
    private readonly Button retry;
    private readonly ScrollViewer scroll;
    private SettingsSnapshot snapshot = new();
    private bool rebuilding;
    private bool closed;
    private int selectedPage = -1;

    public SettingsWindow(string pipeName, bool smokeTest)
    {
        connection = new SettingsConnection(pipeName);
        this.smokeTest = smokeTest;
        Title = "Project Eye";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1120, 790));

        navigation = new NavigationView
        {
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            ExpandedModeThresholdWidth = 880,
            OpenPaneLength = 220
        };
        pageBody = new StackPanel { Padding = new Thickness(28, 20, 28, 28), Spacing = 8, MaxWidth = 980 };
        scroll = new ScrollViewer { Content = pageBody, HorizontalScrollMode = ScrollMode.Disabled };
        retry = new Button();
        retry.Click += async (_, _) => await Request("retry", selectedPage);
        status = new InfoBar { IsClosable = true, Margin = new Thickness(22, 8, 22, 0) };
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.Children.Add(status);
        Grid.SetRow(scroll, 1);
        panel.Children.Add(scroll);
        navigation.Content = panel;
        navigation.SelectionChanged += async (_, args) =>
        {
            if (!rebuilding && args.SelectedItem is NavigationViewItem item && item.Tag is int page && page != selectedPage)
            {
                selectedPage = page;
                await Request("load", page);
            }
        };
        Content = navigation;
        AppWindow.Closing += async (_, args) =>
        {
            if (closeAfterSaving) return;
            args.Cancel = true;
            if (commitFocusedText != null) await commitFocusedText();
            await connection.DrainAsync();
            closeAfterSaving = true;
            Close();
        };
        Closed += (_, _) => { closed = true; connection.Dispose(); };
        navigation.Loaded += Start;
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        navigation.Loaded -= Start;
        try
        {
            await connection.ConnectAsync();
            selectedPage = 0;
            await Request("load", selectedPage);
            if (smokeTest) await VerifySettingsWindow();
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
        string[] controls = ["resume", "interactive", "animation", "startShortcut", "language", "version"];
        for (int page = 0; page < controls.Length; page++)
        {
            selectedPage = page;
            if (await Request("load", page) is not { Error: null })
                throw new InvalidOperationException($"Could not load WinUI settings page {page}.");

            var control = pageBody.Children.OfType<Border>()
                .Select(card => card.Child).OfType<Grid>()
                .SelectMany(row => row.Children)
                .FirstOrDefault(child => AutomationProperties.GetAutomationId(child) == controls[page]);
            if (control is not FrameworkElement element || element.XamlRoot == null)
                throw new InvalidOperationException($"The WinUI settings control {controls[page]} was not mounted.");

            if (page == 0 && control is ToggleSwitch toggle)
            {
                bool value = !toggle.IsOn;
                toggle.IsOn = value;
                await connection.DrainAsync();
                var updated = (await connection.SendAsync("load", page)).Fields.Single(field => field.Id == "resume");
                if (updated.IsOn != value) throw new InvalidOperationException("The WinUI toggle did not update the host.");
            }
        }
        Close();
    }

    private async Task<SettingsSnapshot?> Request(string operation, int page, SettingField? field = null, object? value = null)
    {
        try
        {
            var response = await connection.SendAsync(operation, page, field?.Id, value);
            if (closed || selectedPage != page) return null;
            if (operation == "preview") return response;

            if (response.Pages.Length != 0)
            {
                bool samePage = snapshot.Page == response.Page;
                bool rebuild = operation == "load" || !samePage || field?.Kind is "audio" or "image" or "hotkey" ||
                    !snapshot.Pages.SequenceEqual(response.Pages) || snapshot.Dark != response.Dark ||
                    !snapshot.Fields.Select(LayoutKey).SequenceEqual(response.Fields.Select(LayoutKey));
                var oldPages = snapshot.Pages;
                snapshot = response;
                if (!oldPages.SequenceEqual(snapshot.Pages)) UpdateNavigation();
                navigation.RequestedTheme = snapshot.Dark ? ElementTheme.Dark : ElementTheme.Light;
                if (rebuild) RenderPage(!samePage || operation == "load");
            }
            ShowStatus(response);
            return response;
        }
        catch (Exception error) when (IsConnectionError(error))
        {
            ShowConnectionError();
            return null;
        }
    }

    private static bool IsConnectionError(Exception error) =>
        error is IOException or TimeoutException or ObjectDisposedException or OperationCanceledException or System.Text.Json.JsonException;

    private static string LayoutKey(SettingField f) => string.Join("\n", f.Id, f.Group, f.Title, f.Hint, f.Enabled,
        f.Choices == null ? "" : string.Join("\n", f.Choices.Select(choice => choice.Id + "=" + choice.Title)));

    private void ShowConnectionError()
    {
        if (closed) return;
        status.ActionButton = null;
        status.Severity = InfoBarSeverity.Error;
        status.Message = "Project Eye · Settings connection closed / 设置连接已断开";
        status.IsOpen = true;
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
            if (index == selectedPage) navigation.SelectedItem = item;
        }
        rebuilding = false;
    }

    private void RenderPage(bool goToTop)
    {
        rebuilding = true;
        pageBody.Children.Clear();
        pageBody.Children.Add(new TextBlock
        {
            Text = snapshot.Pages[snapshot.Page], FontSize = 32,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12)
        });
        string? group = null;
        foreach (var field in snapshot.Fields)
        {
            if (group != field.Group)
            {
                pageBody.Children.Add(new TextBlock
                {
                    Text = field.Group, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Margin = new Thickness(2, 16, 0, 3), TextWrapping = TextWrapping.Wrap
                });
                group = field.Group;
            }
            pageBody.Children.Add(MakeRow(field, snapshot.Page));
        }
        if (goToTop) scroll.ChangeView(null, 0, null, disableAnimation: true);
        rebuilding = false;
    }

    private UIElement MakeRow(SettingField field, int page)
    {
        var row = new Grid { ColumnSpacing = 18, RowSpacing = 8, Padding = new Thickness(16, 10, 16, 10), MinHeight = 58 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        label.Children.Add(new TextBlock { Text = field.Title, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (!string.IsNullOrWhiteSpace(field.Hint))
        {
            label.Children.Add(new TextBlock { Text = field.Hint, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.78 });
        }
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.Children.Add(label);
        FrameworkElement control = MakeControl(field, page);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is Control interactive) interactive.IsEnabled = field.Enabled;
        AutomationProperties.SetName(control, field.Title);
        AutomationProperties.SetAutomationId(control, field.Id);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        row.SizeChanged += (_, args) =>
        {
            bool stacked = field.Kind == "days" || args.NewSize.Width < 420;
            Grid.SetRow(control, stacked ? 1 : 0);
            Grid.SetColumn(control, stacked ? 0 : 1);
            Grid.SetColumnSpan(control, stacked ? 2 : 1);
            Grid.SetColumnSpan(label, stacked ? 2 : 1);
        };

        return new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(snapshot.Dark ? Color.FromArgb(255, 62, 62, 65) : Color.FromArgb(255, 223, 225, 231)),
            Background = new SolidColorBrush(snapshot.Dark ? Color.FromArgb(255, 42, 42, 44) : Color.FromArgb(255, 253, 253, 254)),
            Child = row
        };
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
                toggle.Toggled += async (_, _) => await Set(toggle.IsOn);
                return toggle;
            case "number":
                return NumberControl(field, Set);
            case "days":
                return WeekdayControls(field, Set);
            case "time":
                var time = new TimePicker { ClockIdentifier = "24HourClock", Time = TimeSpan.FromMinutes(field.IntValue) };
                time.TimeChanged += async (_, args) => await Set((int)args.NewTime.TotalMinutes);
                return time;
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
                async Task Commit()
                {
                    if (input.Text == previousText) return;
                    previousText = input.Text;
                    await Set(previousText);
                }
                input.GotFocus += (_, _) => commitFocusedText = Commit;
                input.LostFocus += async (_, _) =>
                {
                    commitFocusedText = null;
                    await Commit();
                };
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
                button.Click += async (_, _) => await Request("action", page, field);
                return button;
            case "preview":
                var preview = new Button { Content = field.Title };
                preview.Click += async (_, _) => await ShowPreview(page);
                return preview;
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
                Content = day.Title, IsChecked = selected[index], Margin = new Thickness(0, 0, 6, 6)
            };
            toggle.Click += async (_, _) => await set(new { Index = index, Selected = toggle.IsChecked == true });
            days.Children.Add(toggle);
        }
        return days;
    }

    private FrameworkElement NumberControl(SettingField field, Func<object, Task> set)
    {
        var values = Enumerable.Range(field.Minimum, field.Maximum - field.Minimum + 1)
            .Select(value => new SettingChoice(value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                value == 0 && field.Unlimited != null ? field.Unlimited : $"{value} {field.Hint}"))
            .ToArray();
        var picker = new ComboBox { MinWidth = 120, MaxWidth = 235, ItemsSource = values };
        picker.SelectedIndex = Math.Clamp(field.IntValue - field.Minimum, 0, values.Length - 1);
        picker.SelectionChanged += async (_, _) =>
        {
            if (picker.SelectedIndex >= 0) await set(picker.SelectedIndex + field.Minimum);
        };
        if (field.Presets == null) return picker;

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(picker);
        var menu = new MenuFlyout();
        foreach (int preset in field.Presets)
        {
            var option = new MenuFlyoutItem { Text = $"{preset} {field.Hint}" };
            option.Click += (_, _) => picker.SelectedIndex = preset - field.Minimum;
            menu.Items.Add(option);
        }
        panel.Children.Add(new DropDownButton { Content = "\u22ef", Flyout = menu });
        return panel;
    }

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
            play.Click += async (_, _) => await Request("play", page, field);
            panel.Children.Add(play);
        }
        var reset = new Button { Content = snapshot.Restore, IsEnabled = field.StringValue.Length > 0 };
        reset.Click += async (_, _) => await Request("set", page, field, "");
        panel.Children.Add(reset);
        return panel;
    }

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

    private async Task ShowPreview(int page)
    {
        var result = await Request("preview", page);
        if (result?.Preview == null)
        {
            if (result != null) ShowStatus(result);
            return;
        }
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(Convert.FromBase64String(result.Preview));
            await writer.StoreAsync();
            await writer.FlushAsync();
        }
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        var dialog = new ContentDialog
        {
            XamlRoot = navigation.XamlRoot,
            Title = snapshot.Pages[page],
            Content = new Image { Source = bitmap, MaxWidth = 520, MaxHeight = 320 },
            CloseButtonText = snapshot.Confirm,
            RequestedTheme = navigation.RequestedTheme
        };
        await dialog.ShowAsync();
    }
}
