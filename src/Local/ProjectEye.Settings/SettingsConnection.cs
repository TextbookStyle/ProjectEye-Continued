using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace ProjectEye.Settings;

internal sealed class SettingsConnection : IDisposable
{
    private readonly NamedPipeClientStream pipe;
    private readonly StreamReader reader;
    private readonly StreamWriter writer;
    private readonly SemaphoreSlim requests = new(1);
    private readonly CancellationTokenSource lifetime = new();

    public SettingsConnection(string pipeName)
    {
        pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        var encoding = new UTF8Encoding(false);
        reader = new StreamReader(pipe, encoding, false, 4096, leaveOpen: true);
        writer = new StreamWriter(pipe, encoding, 4096, leaveOpen: true);
    }

    public Task ConnectAsync() => pipe.ConnectAsync(6000, lifetime.Token);

    public async Task<SettingsSnapshot> SendAsync(string operation, int page, string? id = null, object? value = null)
    {
        var cancellation = lifetime.Token;
        await requests.WaitAsync(cancellation);
        try
        {
            var json = JsonSerializer.Serialize(new { Operation = operation, Page = page, Id = id, Value = value });
            await writer.WriteLineAsync(json.AsMemory(), cancellation);
            await writer.FlushAsync(cancellation);
            string message = await reader.ReadLineAsync(cancellation) ?? throw new EndOfStreamException();
            return JsonSerializer.Deserialize<SettingsSnapshot>(message) ?? throw new InvalidDataException();
        }
        finally
        {
            requests.Release();
        }
    }

    public async Task DrainAsync()
    {
        await requests.WaitAsync();
        requests.Release();
    }

    public void Dispose()
    {
        lifetime.Cancel();
        pipe.Dispose();
    }
}

internal sealed class SettingsSnapshot
{
    public int Page { get; set; }
    public string[] Pages { get; set; } = [];
    public SettingField[] Fields { get; set; } = [];
    public StatisticsSnapshot? Statistics { get; set; }
    public TimelineSnapshot? Timeline { get; set; }
    public string? Error { get; set; }
    public string? Notice { get; set; }
    public bool CanRetry { get; set; }
    public bool Dark { get; set; }
    public int LayoutRevision { get; set; }
    public bool IsLayoutEditorOpen { get; set; }
    public string? Preview { get; set; }
    public WelcomeInfo? Welcome { get; set; }
    public QuickStartProgress? QuickStartProgress { get; set; }
    public string Play { get; set; } = "";
    public string SoundPlaybackFailed { get; set; } = "";
    public string Restore { get; set; } = "";
    public string Retry { get; set; } = "";
    public string ChooseAudio { get; set; } = "";
    public string ChooseImage { get; set; } = "";
    public string Empty { get; set; } = "";
    public string Add { get; set; } = "";
    public string Remove { get; set; } = "";
    public string NextDay { get; set; } = "";
    public string ShortcutPrompt { get; set; } = "";
}

internal sealed record StatisticsSnapshot(bool Month, string Title, bool CanNext, bool CanPrevious, int Offset,
    string[] Weekdays, StatisticsDay[] Days, string[] Metrics, string[] Totals, string Longest, string Average,
    string Insight, bool Recording, int ReminderMinutes, long CompletedBreaks, Dictionary<string, string> Labels);

internal sealed record StatisticsDay(string Date, string Label, string Detail, bool Today, bool Future,
    double[] Values, string[] Amounts, int LongestSeconds, int CompletedBreaks, string Longest, string Average);

internal sealed record TimelineSnapshot(string Date, int From, int To, int Completed, string Longest,
    TimelineTick[] Ticks, TimelineSegment[] Segments);

internal sealed record TimelineTick(int At, string Label);

internal sealed record TimelineSegment(int Start, int End, string Kind, bool Active, string Label);

internal sealed record WelcomeInfo(string Title, string Heading, string Purpose, string Example, string SettingsHint,
    string PreviewTitle, string Practice, string FullScreen, string Compact, string Confirm,
    string PreviewUnavailable, bool ShowOnLaunch, QuickStartProgress Progress);

internal sealed record QuickStartProgress(string State, string? Feedback);

internal sealed class SettingField
{
    public string Id { get; set; } = "";
    public string Group { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Hint { get; set; }
    public string Kind { get; set; } = "";
    public bool Enabled { get; set; }
    public JsonElement Value { get; set; }
    public SettingChoice[]? Choices { get; set; }
    public int Minimum { get; set; }
    public int Maximum { get; set; }
    public string? Unit { get; set; }
    public bool IsSubSetting { get; set; }
    public bool IsNextDay { get; set; }
    public string? ActionLabel { get; set; }

    public string StringValue => Value.ValueKind == JsonValueKind.String ? Value.GetString() ?? "" : "";
    public int IntValue => Value.ValueKind == JsonValueKind.Number && Value.TryGetInt32(out int value) ? value : 0;
    public bool IsOn => Value.ValueKind == JsonValueKind.True;
}

internal sealed record SettingChoice(string Id, string Title)
{
    public override string ToString() => Title;
}
