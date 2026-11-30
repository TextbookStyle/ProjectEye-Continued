using Project1.UI.Controls;
using ProjectEye;
using ProjectEye.Core;
using ProjectEye.Core.Net;
using ProjectEye.Core.Service;
using ProjectEye.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
