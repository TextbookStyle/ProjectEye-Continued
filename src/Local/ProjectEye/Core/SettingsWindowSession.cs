using Newtonsoft.Json.Linq;
using Project1.UI.Controls;
using ProjectEye.Models;
using ProjectEye.ViewModels;
using ProjectEye.Core.Service;
using ProjectEye.Core.Models.Statistic;
using ProjectEye.Database;
using ProjectEye.Views;
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProjectEye.Core
{
    internal sealed class SettingsWindowSession
    {
        private const string Repository = "https://github.com/TextbookStyle/ProjectEye-Continued";
        internal const int StatisticsPage = 5;
        private static readonly string[] PageTitles =
        {
            "SettingsBreaks", "SettingsPomodoro", "SettingsAppearance", "Hotkeys", "General", "Statistics", "SettingsAbout"
        };

        private readonly OptionsViewModel m;
        private readonly bool showWelcome;
        private bool statisticsMonth;
        private DateTime statisticsDate = DateTime.Today;

        internal SettingsWindowSession(OptionsViewModel model, bool showWelcome)
        {
            m = model;
            this.showWelcome = showWelcome;
        }

        internal object Handle(JObject request)
        {
            int page = request.Value<int>("Page");
            if (page < 0 || page >= PageTitles.Length) throw new ArgumentException("Unknown settings page.");
            string operation = request.Value<string>("Operation");
            if (page == 0 && (operation == "quickStartStatus" || operation == "quickStartTrial"))
            {
                if (operation == "quickStartTrial") m.TryPracticeReminder(ReadBool(request["Value"]));
                return new { QuickStartProgress = QuickStartProgress() };
            }

            if (operation == "preview" && page == 2)
            {
                return new { Preview = EncodePreview(ReminderPreview.Capture(m.ReminderPreview.Content)) };
            }

            if (operation == "welcomePreview" && page == 0)
            {
                return new { Preview = EncodePreview(m.CreateWelcomePreview(ReadBool(request["Value"]))) };
            }

            if (operation == "layoutStatus" && page == 2)
            {
                return new { m.LayoutRevision, m.IsLayoutEditorOpen };
            }

            if (page == StatisticsPage && operation == "statisticsTimeline")
                return new { Timeline = BuildTimeline(ReadText(request["Value"])) };

            string error = null;
            string notice = null;
            if (page == StatisticsPage && operation == "statisticsPeriod")
            {
                switch (ReadText(request["Value"]))
                {
                    case "week": statisticsMonth = false; statisticsDate = DateTime.Today; break;
                    case "month": statisticsMonth = true; statisticsDate = DateTime.Today; break;
                    case "today": statisticsDate = DateTime.Today; break;
                    case "previous": ShiftStatisticsPeriod(-1); break;
                    case "next": ShiftStatisticsPeriod(1); break;
                    default: throw new ArgumentException("Unknown statistics period.");
                }
            }
            if (operation == "load")
            {
                m.SelectedAppearanceIndex = 1;
                m.SelectedSectionIndex = page;
                if (page == 2 && m.ReminderPreview.Displays == null) m.ReminderPreview.Refresh();
            }
            var fields = Build(page).ToArray();
            if (operation == "set" || operation == "action")
            {
                var field = fields.SingleOrDefault(f => f.Id == request.Value<string>("Id"));
                if (field == null || !field.Enabled) throw new ArgumentException("Unknown settings field.");
                var value = request["Value"];
                m.Model.ShowModal = false;
                if (field.Write == null) throw new ArgumentException("Field is read-only.");
                field.Write(value);
                if (operation == "set") m.QueueSettingsChange();
                if (!m.SavePendingChanges()) error = m.SaveError;
                if (m.Model.ShowModal)
                {
                    notice = m.Model.ModalText;
                    m.Model.ShowModal = false;
                }
                fields = Build(page).ToArray();
            }
            else if (operation == "retry")
            {
                if (!m.SavePendingChanges()) error = m.SaveError;
            }
            else if (page == 0 && operation == "quickStartFinish")
            {
                if (!m.CompleteQuickStart()) error = m.SaveError;
            }
            else if (operation != "load" && !(page == 2 && operation == "refreshLayout") &&
                !(page == StatisticsPage && operation == "statisticsPeriod"))
            {
                throw new ArgumentException("Unknown settings operation.");
            }

            var schedule = m.WorkSchedule;
            if (page == 0 && error == null)
            {
                if (schedule.HasDayError) error = Text("SettingsWorkDaysError");
                else if (schedule.HasTimeError) error = Text("SettingsWorkTimesError");
            }

            return new
            {
                Page = page,
                m.LayoutRevision,
                m.IsLayoutEditorOpen,
                Pages = PageTitles.Select(Text).ToArray(),
                Fields = fields,
                Statistics = page == StatisticsPage ? BuildStatistics() : null,
                Error = error,
                Notice = notice,
                CanRetry = m.HasSaveError,
                Dark = m.Model.SelectedThemeName == "Dark",
                Version = m.Model.Version,
                Welcome = page == 0 ? new
                {
                    Title = Text("QuickStart"),
                    Heading = Text("WelcomeHeading"),
                    Purpose = Text("WelcomePurpose"),
                    Example = Text("WelcomeExample"),
                    SettingsHint = Text("WelcomeSettingsHint"),
                    PreviewTitle = Text("WelcomePreview"),
                    Practice = Text("QuickStartPractice"),
                    FullScreen = Text("QuickStartFullScreen"),
                    Compact = Text("QuickStartCompact"),
                    Confirm = Text("WelcomeConfirm"),
                    PreviewUnavailable = Text("WelcomePreviewUnavailable"),
                    ShowOnLaunch = showWelcome && m.ShouldShowWelcome,
                    Progress = QuickStartProgress()
                } : null,
                Play = Text("SettingsPlaySound"),
                SoundPlaybackFailed = Text("SettingsSoundPlaybackFailed"),
                Restore = Text("SettingsResetSound"),
                Retry = Text("SettingsRetrySave"),
                ChooseAudio = Text("SettingsChooseAudio"),
                ChooseImage = Text("SettingsChooseImage"),
                Empty = Text("None"),
                Add = Text("Add"),
                Remove = Text("Remove"),
                NextDay = Text("SettingsNextDay"),
                ShortcutPrompt = Text("Pleasepressakey")
            };
        }

        private object QuickStartProgress() => new
        {
            State = m.QuickStartPractice.ToString(),
            Feedback = m.QuickStartFeedback
        };

        private IEnumerable<Field> Build(int page)
        {
            var o = m.Model;
            var data = o.Data;
            var g = data.General;
            var b = data.Behavior;
            var style = data.Style;
            var t = data.Tomato;
            var s = m.WorkSchedule;
            switch (page)
            {
                case 0:
                    yield return Number("interval", "SettingsTiming", "Notificationinterval", m.ReminderInterval);
                    yield return Number("restDuration", "SettingsTiming", "Breaktimelength", m.RestDuration);
                    yield return Toggle("resume", "SettingsTiming", "SettingsResumeTimer", b.ResumeTimerAfterUnlock, x => b.ResumeTimerAfterUnlock = x, "SettingsResumeTimerHint");
                    yield return Toggle("workSchedule", "WorkSchedule", "WorkScheduleEnabled", s.Enabled, x => s.Enabled = x, "WorkScheduleHint");
                    if (s.Enabled)
                    {
                        var days = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
                        var selectedDays = new[] { s.Monday, s.Tuesday, s.Wednesday, s.Thursday, s.Friday, s.Saturday, s.Sunday };
                        Action<bool>[] setDays =
                        {
                            x => s.Monday = x, x => s.Tuesday = x, x => s.Wednesday = x, x => s.Thursday = x,
                            x => s.Friday = x, x => s.Saturday = x, x => s.Sunday = x
                        };
                        yield return new Field
                        {
                            Id = "weekdays",
                            Group = Text("WorkSchedule"),
                            Title = Text("WorkScheduleDays"),
                            Kind = "days",
                            Value = selectedDays,
                            Choices = days.Select((day, i) => new Choice(i.ToString(), Text("Settings" + day))).ToArray(),
                            Write = change => setDays[ReadInt(change["Index"], 0, 6)](ReadBool(change["Selected"]))
                        };
                        yield return Clock("scheduleStart", "WorkSchedule", "WorkScheduleStart", s.StartMinute, x => s.StartMinute = x);
                        var end = Clock("scheduleEnd", "WorkSchedule", "WorkScheduleEnd", s.EndMinute, x => s.EndMinute = x);
                        end.IsNextDay = s.IsOvernight;
                        yield return end;
                    }
                    yield return Toggle("compact", "SettingsBreakBehavior", "SettingsCompactReminder", o.UseCompactReminder, x => o.UseCompactReminder = x, "SettingsCompactReminderHint");
                    yield return Toggle("ask", "SettingsBreakBehavior", "SettingsAskBeforeBreak", o.IsTipAsk, x => o.IsTipAsk = x, "SettingsAskHint");
                    if (!o.UseCompactReminder && !o.IsTipAsk)
                    {
                    yield return Toggle("passThrough", "SettingsBreakBehavior", "Enablemousepassthroughduringfullscreennotification", o.IsThruTipWindow, x => o.IsThruTipWindow = x, "SettingsPassThroughHint");
                    }
                    if (o.IsTipAsk)
                    {
                    bool unlimited = m.ReminderWait.Value == 0;
                    yield return Number("wait", "SettingsBreakBehavior", "SettingsReminderWait",
                        m.ReminderWait, b.LastFiniteReminderWaitSeconds);
                    var waitUnlimited = Toggle("waitUnlimited", "SettingsBreakBehavior", "WheelUnlimited", unlimited,
                        enabled => m.ReminderWait.Value = enabled ? 0 : b.LastFiniteReminderWaitSeconds);
                    waitUnlimited.IsSubSetting = true;
                    yield return waitUnlimited;
                    yield return Toggle("timeout", "SettingsBreakBehavior", "HandleTimeoutAutoRest", b.IsHandleTimeoutRest, x => b.IsHandleTimeoutRest = x, "SettingsTimeoutBehaviorHint");
                    }
                    yield return Toggle("disableSkip", "SettingsBreakBehavior", "Breakscannotbeskipped", b.IsDisabledSkip, x => b.IsDisabledSkip = x);
                    yield return Toggle("breakSound", "SettingsBreakBehavior", "Soundforbreakend", g.Sound, x => g.Sound = x);
                    if (g.Sound) yield return FileField("breakAudio", "SettingsBreakBehavior", "SettingsCustomBreakEndSound", m.BreakEndSound, true);
                    yield return Toggle("preAlert", "SettingsPreAlert", "SettingsPreAlert", o.IsPreAlert, x => o.IsPreAlert = x, "SettingsPreAlertHint");
                    if (o.IsPreAlert)
                    {
                    yield return Toggle("notifySound", "SettingsPreAlert", "Popupsound", style.IsPreAlertSound, x => style.IsPreAlertSound = x);
                    yield return Number("preAlertLead", "SettingsPreAlert", "SettingsPreAlertLead", m.PreAlertLead);
                        yield return ChoiceField("preAlertAction", "SettingsPreAlert", "Defaultactionafterthepopup",
                            o.SelectedPreAlertAction?.Value, o.PreAlertActions.Select(x => new Choice(x.Value, x.DisplayName)),
                            x => o.SelectedPreAlertAction = o.PreAlertActions.Single(item => item.Value == x));
                        yield return FileField("preAlertIcon", "SettingsPreAlert", "Icon", m.PreAlertIcon, false);
                        yield return Input("preAlertTitle", "SettingsPreAlert", "SettingsPopupTitle", style.PreAlertTitle, x => style.PreAlertTitle = x);
                        yield return Input("preAlertSubtitle", "SettingsPreAlert", "SettingsPopupSubtitle", o.PreAlertSubtitle, x => o.PreAlertSubtitle = x);
                        yield return Input("preAlertMessage", "SettingsPreAlert", "SettingsPopupMessage", o.PreAlertMessage, x => o.PreAlertMessage = x);
                    }
                    yield return Toggle("fullScreenApps", "SettingsDoNotDisturb", "Donotdisturbwhenrunningfullscreenapplications", b.IsFullScreenBreak, x => b.IsFullScreenBreak = x);
                    yield return Toggle("processListEnabled", "SettingsDoNotDisturb", "Donotdisturbwhenfollowingprocessesarerunning", o.IsBreakProgressList, x => o.IsBreakProgressList = x);
                    if (o.IsBreakProgressList)
                    {
                        yield return new Field { Id = "processAdd", Group = Text("SettingsDoNotDisturb"), Title = Text("SettingsAddProcess"),
                            Kind = "process", Write = x => m.addBreackProcessCommand.Execute(ReadText(x).Trim()) };
                        foreach (var process in b.BreakProgressList)
                        {
                            string selected = process;
                            yield return new Field { Id = "process:" + selected, Group = Text("SettingsDoNotDisturb"), Title = selected,
                                Kind = "action", ActionLabel = Text("Remove"),
                                Write = _ => { o.SelectedItem = selected; m.removeBreackProcessCommand.Execute(null); } };
                        }
                    }
                    break;
                case 1:
                    yield return Number("workDuration", "SettingsTiming", "Work", m.WorkDuration);
                    yield return Number("shortBreak", "SettingsTiming", "SettingsShortBreak", m.ShortBreakDuration);
                    yield return Number("longBreak", "SettingsTiming", "SettingsLongBreak", m.LongBreakDuration);
                    yield return Toggle("interactive", "SettingsPomodoroBehavior", "Tomato_IsEnabledInteractiveModel", t.IsEnabledInteractiveModel, x => t.IsEnabledInteractiveModel = x, "SettingsInteractionHint");
                    yield return Toggle("soundStart", "SettingsPomodoroBehavior", "Soundforworksstart", t.IsWorkStartSound, x => t.IsWorkStartSound = x);
                    if (t.IsWorkStartSound) yield return FileField("startAudio", "SettingsPomodoroBehavior", "SettingsCustomWorkStartSound", m.WorkStartSound, true);
                    yield return Toggle("soundEnd", "SettingsPomodoroBehavior", "Soundforworksend", t.IsWorkEndSound, x => t.IsWorkEndSound = x);
                    if (t.IsWorkEndSound) yield return FileField("endAudio", "SettingsPomodoroBehavior", "SettingsCustomWorkEndSound", m.WorkEndSound, true);
                    break;
                case 2:
                    yield return ChoiceField("theme", "Theme", "Theme", o.SelectedThemeName,
                        o.Themes.Select(x => new Choice(x.ThemeName, x.DisplayName)), x => o.SelectedThemeName = x);
                    yield return Toggle("darkMode", "Theme", "Switchtodarkthemeautomatically", o.IsAutoDark, x => o.IsAutoDark = x);
                    if (o.IsAutoDark)
                    {
                        yield return Clock("darkStart", "Theme", "SettingsDarkStart", m.DarkStart.Value, x => m.DarkStart.Value = x);
                        yield return Clock("darkEnd", "Theme", "SettingsDarkEnd", m.DarkEnd.Value, x => m.DarkEnd.Value = x);
                    }
                    const string fullscreen = "SettingsAppearanceReminder";
                    yield return ChoiceField("animation", fullscreen, "Fullscreennotificationanimation",
                        o.SelectedAnimation?.ID.ToString(), o.Animations.Select(x => new Choice(x.ID.ToString(), x.DisplayName)),
                        x => o.SelectedAnimation = o.Animations.Single(item => item.ID.ToString() == x));
                    var preview = m.ReminderPreview;
                    if (preview.SelectedDisplay != null)
                    {
                        yield return ChoiceField("display", fullscreen, "SettingsDisplay", preview.SelectedDisplay.Screen.DeviceName,
                            preview.Displays.Select(x => new Choice(x.Screen.DeviceName, x.Label)),
                            x => preview.SelectedDisplay = preview.Displays.Single(item => item.Screen.DeviceName == x));
                        yield return ChoiceField("previewTheme", fullscreen, "SettingsPreviewTheme", preview.SelectedThemeName,
                            preview.Themes.Select(x => new Choice(x.ThemeName, x.DisplayName)), x => preview.SelectedThemeName = x);
                        yield return ChoiceField("previewState", fullscreen, "SettingsPreviewState", preview.PreviewStateIndex.ToString(),
                            new[] { new Choice("0", Text("SettingsPreviewWaiting")), new Choice("1", Text("SettingsPreviewCountdown")) },
                            x => preview.PreviewStateIndex = int.Parse(x));
                        yield return new Field { Id = "preview", Group = Text(fullscreen), Title = Text("SettingsReminderPreview"), Kind = "preview" };
                        if (preview.CanEditText)
                        {
                            yield return Input("reminderText", fullscreen, "SettingsReminderText", preview.Text, x => preview.Text = x, true);
                        }
                        yield return ActionField("layout", fullscreen, "SettingsEditLayout", "SettingsEditLayout",
                            () => m.openWindowCommand.Execute("TipViewDesignWindow"));
                    }
                    yield return FileField("workImage", "SettingsAppearanceImages", "SettingsWorkImage", m.WorkIllustration, false);
                    yield return FileField("restImage", "SettingsAppearanceImages", "SettingsRestImage", m.RestIllustration, false);
                    yield return FileField("skipImage", "SettingsAppearanceImages", "SettingsSkipImage", m.SkipIllustration, false);
                    break;
                case 3:
                    yield return Shortcut("startShortcut", "SettingsResetShortcut", data.KeyboardShortcuts.Reset, x => data.KeyboardShortcuts.Reset = x);
                    yield return Shortcut("skipShortcut", "SettingsRestartShortcut", data.KeyboardShortcuts.NoReset, x => data.KeyboardShortcuts.NoReset = x);
                    break;
                case 4:
                    yield return Toggle("startup", "SettingsSystem", "Autostartatboot", g.Startup, x => g.Startup = x);
                    yield return Toggle("statistics", "SettingsSystem", "Statistics", g.Data, x => g.Data = x, "SettingsStatisticsHint");
                    yield return ChoiceField("language", "SettingsSystem", "Language", o.SelectedLanguage?.Value,
                        o.Languages.Select(x => new Choice(x.Value, x.DisplayName)), x => o.SelectedLanguage = o.Languages.Single(item => item.Value == x));
                    yield return ActionField("desktopShortcut", "SettingsSystem", "SettingsDesktopShortcut", "SettingsCreateShortcut", () => m.inkCommand.Execute(null));
                    break;
                case StatisticsPage:
                    if (statisticsMonth)
                    {
                        yield return ActionField("exportStatistics", "Statistics", "ExportMonthData", "ExportMonthData",
                            () => ExportStatistics(false));
                        yield return ActionField("exportStatisticsImage", "Statistics", "StatsExportImage", "StatsExportImage",
                            () => ExportStatistics(true));
                    }
                    break;
                case 6:
                    yield return new Field { Id = "version", Group = Text("SettingsVersion"), Title = Text("Version"), Kind = "label", Value = o.Version };
                    yield return ActionField("update", "SettingsVersion", "Checkforupdates", "SettingsOpen", () => m.updateCommand.Execute(null));
                    yield return Link("releases", "SettingsVersion", "SettingsReleaseHistory", "/releases");
                    yield return Link("contributors", "SettingsResources", "Contributors", "/graphs/contributors");
                    yield return Link("help", "SettingsResources", "SettingsHelpLabel", "#使用帮助");
                    yield return Link("source", "SettingsResources", "SettingsSourceLabel", "");
                    yield return Link("feedback", "SettingsResources", "SettingsFeedbackLabel", "/issues/new");
                    break;
            }
        }

        private void ShiftStatisticsPeriod(int direction)
        {
            var start = StartOfStatisticsPeriod(statisticsDate, statisticsMonth);
            var today = DateTime.Today;
            if (direction > 0 && start >= StartOfStatisticsPeriod(today, statisticsMonth)) return;
            if (direction < 0 && !CanGoBack(start, statisticsMonth)) return;
            statisticsDate = statisticsMonth ? start.AddMonths(direction) : start.AddDays(7 * direction);
        }

        internal static DateTime StartOfStatisticsPeriod(DateTime date, bool month) => month
            ? new DateTime(date.Year, date.Month, 1)
            : date.Date.AddDays(-((int)date.DayOfWeek + 6) % 7);

        private static bool CanGoBack(DateTime start, bool month) => month
            ? start > DateTime.MinValue : start >= DateTime.MinValue.AddDays(7);

        private void ExportStatistics(bool image)
        {
            var viewModel = (StatisticViewModel)WindowManager.GetCreateViewModel("StatisticWindow");
            viewModel.Data.Year = statisticsDate.Year;
            viewModel.Data.Month = statisticsDate.Month;
            viewModel.RefreshData();
            (image ? viewModel.GenerateMonthlyDataImgCommand : viewModel.exportDataCommand).Execute(null);
        }

        private static CultureInfo StatisticsCulture => CultureInfo.GetCultureInfo(
            Application.Current.Resources[Project1.UI.Cores.UIDefaultSetting.LanguageResourceKey]
            is System.Windows.Markup.XmlLanguage language ? language.IetfLanguageTag : "en-US");

        private static StatisticService StatisticsService =>
            (StatisticService)WindowManager.serviceCollection.GetInstance(typeof(StatisticService).FullName);

        private static object BuildTimeline(string dateKey)
        {
            if (!DateTime.TryParseExact(dateKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date > DateTime.Today)
                throw new ArgumentException("Unknown timeline date.");

            var culture = StatisticsCulture;
            var start = new DateTimeOffset(date.ToUniversalTime());
            var end = new DateTimeOffset(date.AddDays(1).ToUniversalTime());
            var slices = StatisticsService.ReadTimeline(date);
            string Duration(TimeSpan length) => StatisticsDurationConverter.FormatDuration(length.TotalMinutes, "minutes");
            string Clock(DateTimeOffset time) => time.ToLocalTime().ToString("t", culture);
            var longest = slices.Where(slice => slice.Kind == EyeSegmentKind.Screen)
                .Select(slice => slice.End - slice.Start).DefaultIfEmpty().Max();
            var segments = slices.Select(slice =>
            {
                var state = Text("StatsSegment" + slice.Kind);
                if (slice.Active) state += " · " + Text("StatsTimelineActive");
                string endLabel = slice.End == end ? Text("StatsTimelineMidnight") : Clock(slice.End);
                return new
                {
                    Start = (int)(slice.Start - start).TotalSeconds,
                    End = (int)Math.Ceiling((slice.End - start).TotalSeconds),
                    Kind = slice.Kind.ToString(),
                    slice.Active,
                    Label = Clock(slice.Start) + " – " + endLabel + " · " + state + " · " + Duration(slice.End - slice.Start)
                };
            }).ToArray();
            int from = segments.Length == 0 ? 0 : segments.Min(segment => segment.Start) / 3600 * 3600;
            int to = segments.Length == 0 ? 0 : Math.Min((int)(end - start).TotalSeconds,
                (int)Math.Ceiling(segments.Max(segment => segment.End) / 3600.0) * 3600);
            int step = Math.Max(1, (int)Math.Ceiling((to - from) / (4 * 3600.0))) * 3600;
            var ticks = new List<object>();
            if (segments.Length > 0)
            {
                for (int value = from; value < to; value += step)
                {
                    if (value > from && to - value < step / 2) break;
                    ticks.Add(new { At = value, Label = Clock(start.AddSeconds(value)) });
                }
                ticks.Add(new { At = to, Label = to == (end - start).TotalSeconds
                    ? Text("StatsTimelineMidnight") : Clock(start.AddSeconds(to)) });
            }
            return new
            {
                Date = dateKey, From = from, To = to, Ticks = ticks, Segments = segments,
                Completed = slices.Count(slice => slice.CompletedHere),
                Longest = longest == TimeSpan.Zero ? "—" : Duration(longest)
            };
        }

        private object BuildStatistics()
        {
            var culture = StatisticsCulture;
            var start = StartOfStatisticsPeriod(statisticsDate, statisticsMonth);
            var end = statisticsMonth ? start.AddMonths(1) : start.AddDays(7);
            var today = DateTime.Today;
            var rows = StatisticsService.ReadDashboard(start, end).ToLookup(row => row.Date);
            var tomatoes = StatisticContext.ReadRows(db =>
                db.Tomatos.Where(row => row.Date >= start && row.Date < end).ToList()).ToLookup(row => row.Date);
            var dates = Enumerable.Range(0, (end - start).Days).Select(index => start.AddDays(index)).ToArray();
            var metrics = dates.Select(date =>
            {
                var eye = rows[date].FirstOrDefault();
                var tomato = tomatoes[date].FirstOrDefault();
                return new[] { (eye?.WorkingTime ?? 0) * 3600, (eye?.ResetTime ?? 0) * 60,
                    (double)(eye?.SkipCount ?? 0), (double)(tomato?.TomatoCount ?? 0) };
            }).ToArray();
            string Format(double value, int metric) => metric < 2
                ? StatisticsDurationConverter.FormatDuration(value / 60, "minutes")
                : value.ToString("0", culture);
            string DurationOrEmpty(double seconds) => seconds > 0 ? Format(seconds, 0) : "—";
            var longest = rows.SelectMany(group => group).Select(row => row.LongestSessionSeconds).DefaultIfEmpty().Max();
            var samples = rows.SelectMany(group => group).Sum(row => (long)row.CompletedIntervals);
            var sampleSeconds = rows.SelectMany(group => group).Sum(row => (long)row.CompletedIntervalSeconds);
            var names = new[] { "StatsEyeTime", "StatsBreakTime", "StatsSkipCount", "StatsRounds" }.Select(Text).ToArray();
            var days = dates.Select((date, index) =>
            {
                var eye = rows[date].FirstOrDefault();
                return new
                {
                    Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Label = date.ToString(statisticsMonth ? "%d" : "ddd", culture),
                    Detail = date.ToString("D", culture),
                    Today = date == today,
                    Future = date > today,
                    Values = metrics[index],
                    Amounts = metrics[index].Select((value, metric) => Format(value, metric)).ToArray(),
                    LongestSeconds = eye?.LongestSessionSeconds ?? 0,
                    CompletedBreaks = eye?.CompletedIntervals ?? 0,
                    Longest = DurationOrEmpty(eye?.LongestSessionSeconds ?? 0),
                    Average = eye != null && eye.CompletedIntervals > 0
                        ? DurationOrEmpty((double)eye.CompletedIntervalSeconds / eye.CompletedIntervals) : "—"
                };
            }).ToArray();
            return new
            {
                Month = statisticsMonth,
                Title = statisticsMonth ? start.ToString("Y", culture)
                    : start.ToString("d", culture) + " – " + end.AddDays(-1).ToString("d", culture),
                CanNext = start < StartOfStatisticsPeriod(today, statisticsMonth),
                CanPrevious = CanGoBack(start, statisticsMonth),
                Offset = ((int)start.DayOfWeek + 6) % 7,
                Weekdays = Enumerable.Range(1, 7).Select(i => culture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(i % 7))),
                Days = days,
                Metrics = names,
                Totals = names.Select((name, index) => Format(metrics.Sum(day => day[index]), index)),
                Longest = DurationOrEmpty(longest),
                Average = samples == 0 ? "—" : DurationOrEmpty((double)sampleSeconds / samples),
                Insight = samples > 0 ? Text("StatsNextBreak") : Text("StatsRestSuggestion"),
                Recording = m.Model.Data.General.Data,
                ReminderMinutes = m.Model.Data.General.WarnTime,
                CompletedBreaks = samples,
                Labels = new[] { "StatsWeek", "StatsMonth", "StatsPrevious", "StatsNext", "StatsCurrent",
                    "StatsLongest", "StatsAverage", "StatsTimingHint", "StatsEmpty", "StatsRecordingOff", "today",
                    "StatsDailyLongest", "StatsCompletedBreaks", "StatsBreakCount", "StatsDayBreaks", "StatsCurrentInterval",
                    "StatsNoRecord", "StatsSummary", "StatsOtherTrends", "StatsMetric", "StatsHighest",
                    "SettingsMinuteUnit", "Seconds_n", "StatsTimelineTitle", "StatsTimelineEmpty", "StatsTimelineRefresh",
                    "StatsTimelineDetails", "StatsTimelineLoading", "StatsTimelineUnavailable", "StatsSegmentScreen",
                    "StatsSegmentCompletedRest", "StatsSegmentInterruptedRest", "StatsSegmentRest" }.ToDictionary(key => key, Text)
            };
        }

        private static string EncodePreview(BitmapSource bitmap)
        {
            if (bitmap == null) return null;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return Convert.ToBase64String(stream.ToArray());
            }
        }

        internal static string Text(string key)
        {
            return Application.Current.TryFindResource("Lang_" + key) as string ?? key;
        }

        private static Field Toggle(string id, string group, string title, bool value, Action<bool> write, string hint = null)
            => new Field { Id = id, Group = Text(group), Title = Text(title), Hint = hint == null ? null : Text(hint),
                Kind = "toggle", Value = value, Write = x => write(ReadBool(x)) };

        private static Field Number(string id, string group, string title, DurationSetting duration, int? lastFiniteValue = null)
        {
            bool unlimited = lastFiniteValue.HasValue && duration.Value == 0;
            int minimum = lastFiniteValue.HasValue ? 1 : duration.Minimum;
            return new Field
            {
                Id = id, Group = Text(group), Title = Text(title), Kind = "number",
                Value = unlimited ? lastFiniteValue.Value : duration.Value,
                Enabled = !unlimited, Minimum = minimum, Maximum = duration.Maximum,
                Unit = Text(duration.UsesSeconds ? "Seconds_n" : "SettingsMinuteUnit"),
                Write = x => duration.Value = ReadInt(x, minimum, duration.Maximum)
            };
        }

        private static Field Clock(string id, string group, string title, int value, Action<int> write)
            => new Field { Id = id, Group = Text(group), Title = Text(title),
                Kind = "time", Value = value, Write = x => write(ReadInt(x, 0, 1439)) };

        private static Field Input(string id, string group, string title, string value, Action<string> write, bool multiline = false)
            => new Field { Id = id, Group = Text(group), Title = Text(title), Kind = multiline ? "multiline" : "text",
                Value = value, Write = x => write(ReadText(x)) };

        private static Field ChoiceField(string id, string group, string title, string value, IEnumerable<Choice> choices, Action<string> write)
        {
            var items = choices.ToArray();
            return new Field { Id = id, Group = Text(group), Title = Text(title), Kind = "choice", Choices = items, Value = value,
                Write = x =>
                {
                    string selection = ReadText(x);
                    if (!items.Any(option => option.Id == selection)) throw new ArgumentException("Invalid selection.");
                    write(selection);
                } };
        }

        private static Field FileField(string id, string group, string title, FileSetting file, bool sound)
            => new Field { Id = id, Group = Text(group), Title = Text(title), Value = file.Path, Kind = sound ? "audio" : "image",
                Write = x =>
                {
                    string path = ReadText(x);
                    if (path.Length != 0)
                    {
                        if (!Path.IsPathRooted(path) || !File.Exists(path)) throw new ArgumentException("Invalid file.");
                        if (sound && !string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("Audio must be a WAV file.");
                        if (!sound)
                        {
                            using (var stream = File.OpenRead(path))
                            {
                                var bitmap = new BitmapImage();
                                bitmap.BeginInit();
                                bitmap.StreamSource = stream;
                                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                                bitmap.DecodePixelWidth = 64;
                                bitmap.EndInit();
                            }
                        }
                    }
                    file.Path = path;
                } };

        private static Field Shortcut(string id, string title, string value, Action<string> write)
            => new Field { Id = id, Group = Text("SettingsTimerShortcuts"), Title = Text(title), Kind = "hotkey",
                Hint = Text("HotkeyScope"), Value = value, Write = x =>
                {
                    if (x.Type == JTokenType.String && x.Value<string>() == "")
                    {
                        write("");
                        return;
                    }
                    var data = (JObject)x;
                    var key = KeyInterop.KeyFromVirtualKey(ReadInt(data["Key"], 1, 255));
                    if (!Project1UIKeyboardInput.IsShortcutKey(key)) throw new ArgumentException("Invalid shortcut key.");
                    var modifiers = (ModifierKeys)ReadInt(data["Modifiers"], 0, 7);
                    write(Project1UIKeyboardInput.FormatShortcut(key, modifiers));
                } };

        private static Field ActionField(string id, string group, string title, string label, Action action)
            => new Field { Id = id, Group = Text(group), Title = Text(title), Kind = "action",
                ActionLabel = Text(label), Write = _ => action() };

        private Field Link(string id, string group, string title, string path)
            => ActionField(id, group, title, "SettingsView", () => m.openurlCommand.Execute(Repository + path));

        private static string ReadText(JToken token)
        {
            if (token?.Type != JTokenType.String) throw new ArgumentException("Expected text.");
            string text = token.Value<string>();
            if (text.Length > 8192) throw new ArgumentException("Settings text is too long.");
            return text;
        }

        private static bool ReadBool(JToken token)
        {
            if (token?.Type != JTokenType.Boolean) throw new ArgumentException("Expected a boolean.");
            return token.Value<bool>();
        }

        private static int ReadInt(JToken token, int minimum, int maximum)
        {
            if (token?.Type != JTokenType.Integer) throw new ArgumentException("Expected an integer.");
            int value = token.Value<int>();
            if (value < minimum || value > maximum) throw new ArgumentException("Integer is out of range.");
            return value;
        }

        private sealed class Field
        {
            public string Id { get; set; }
            public string Group { get; set; }
            public string Title { get; set; }
            public string Hint { get; set; }
            public string Kind { get; set; }
            public object Value { get; set; }
            public Choice[] Choices { get; set; }
            public int Minimum { get; set; }
            public int Maximum { get; set; }
            public bool Enabled { get; set; } = true;
            public string Unit { get; set; }
            public bool IsSubSetting { get; set; }
            public bool IsNextDay { get; set; }
            public string ActionLabel { get; set; }
            internal Action<JToken> Write { get; set; }
        }

        private sealed class Choice
        {
            public string Id { get; }
            public string Title { get; }

            public Choice(string id, string title)
            {
                Id = id;
                Title = title;
            }
        }
    }
}
