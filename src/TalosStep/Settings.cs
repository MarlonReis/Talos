using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;

namespace TalosStep;

public enum Recording { Off, OnFailure, Always }

public sealed record Settings
{
    public string? Application {get;init;}
    public string? MainWindow {get;init;}
    public string? ReadyControl {get;init;}
    public int OpenTimeoutMs {get;init;}=30000;
    public int StepTimeoutMs {get;init;}=10000;
    public int AttemptTimeoutMs {get;init;}=120000;
    public int PollMs {get;init;}=150;
    public bool ScreenshotOnFailure {get;init;}
    public Recording Video {get;init;}
    public bool EvidenceRequired {get;init;}=true;
    public string EvidenceDirectory {get;init;}=Path.GetFullPath("artifacts/evidence");
    public int FramesPerSecond {get;init;}=4;
    public int QueueCapacity {get;init;}=8;
    public int FinalizationTimeoutMs {get;init;}=30000;
    internal static Settings Read(string? path)
    {
        path=path??Path.GetFullPath("talosstep.json");
        var options=new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
            Converters={new JsonStringEnumConverter<Recording>(allowIntegerValues:false)}
        };
        var settings=File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path),options)
            ?? throw new InvalidDataException("Settings cannot be null.") : new Settings();
        var errors=new List<string>();
        string? Env(string key) => Environment.GetEnvironmentVariable("TALOSSTEP_"+key);
        int Number(string key, int previous)
        {
            if (Env(key) is not string text) return previous;
            if (!int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int value)) errors.Add(key);
            return value;
        }
        bool Flag(string key,bool previous)
        {
            if(Env(key) is not string value) return previous;
            if(!bool.TryParse(value,out var result)) errors.Add(key);
            return result;
        }
        var video=settings.Video;
        if(Env("VIDEO") is string policy)
        {
            if(!Enum.TryParse(policy,true,out video)) errors.Add("VIDEO");
        }
        var result=settings with
        {
            Application=Env("APPLICATION")??settings.Application,
            MainWindow=Env("MAIN_WINDOW")??settings.MainWindow,
            ReadyControl=Env("READY_CONTROL")??settings.ReadyControl,
            OpenTimeoutMs=Number("OPEN_TIMEOUT_MS",settings.OpenTimeoutMs),
            StepTimeoutMs=Number("STEP_TIMEOUT_MS",settings.StepTimeoutMs),
            AttemptTimeoutMs=Number("ATTEMPT_TIMEOUT_MS",settings.AttemptTimeoutMs),
            PollMs=Number("POLL_MS",settings.PollMs),
            EvidenceDirectory=Env("EVIDENCE_DIRECTORY")??settings.EvidenceDirectory,
            Video=video, ScreenshotOnFailure=Flag("SCREENSHOT_ON_FAILURE",settings.ScreenshotOnFailure),
            EvidenceRequired=Flag("EVIDENCE_REQUIRED",settings.EvidenceRequired),
            QueueCapacity=Number("QUEUE_CAPACITY",settings.QueueCapacity),
            FinalizationTimeoutMs=Number("FINALIZATION_TIMEOUT_MS",settings.FinalizationTimeoutMs),
            FramesPerSecond=Number("FRAMES_PER_SECOND",settings.FramesPerSecond)
        };
        if(errors.Count>0) throw new ArgumentException("Invalid environment values: "+string.Join(", ",errors));
        return result;
    }

    /// <summary>The time limits of these settings, as the portable core uses them.</summary>
    internal RunLimits ToLimits()=>new()
    {
        Open=TimeSpan.FromMilliseconds(OpenTimeoutMs),
        Step=TimeSpan.FromMilliseconds(StepTimeoutMs),
        Attempt=TimeSpan.FromMilliseconds(AttemptTimeoutMs),
        Poll=TimeSpan.FromMilliseconds(PollMs)
    };

    internal void Validate(bool attach, bool injected)
    {
        var errors=new List<string>();
        if ((!attach && !injected || Application!=null) && (string.IsNullOrWhiteSpace(Application) ||
            !Path.IsPathFullyQualified(Application) || !Application.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !File.Exists(Application)))
            errors.Add("application");
        if (string.IsNullOrWhiteSpace(MainWindow) && !injected) errors.Add("mainWindow");
        if (!RunLimits.IsLimit(TimeSpan.FromMilliseconds(OpenTimeoutMs))) errors.Add("openTimeoutMs");
        if (!RunLimits.IsLimit(TimeSpan.FromMilliseconds(StepTimeoutMs))) errors.Add("stepTimeoutMs");
        if (!RunLimits.IsLimit(TimeSpan.FromMilliseconds(AttemptTimeoutMs))) errors.Add("attemptTimeoutMs");
        if (!RunLimits.IsPoll(TimeSpan.FromMilliseconds(PollMs))) errors.Add("pollMs");
        if (QueueCapacity is <1 or >64) errors.Add("queueCapacity");
        if (!RunLimits.IsLimit(TimeSpan.FromMilliseconds(FinalizationTimeoutMs))) errors.Add("finalizationTimeoutMs");
        if (!Enum.IsDefined(Video) || FramesPerSecond is <1 or >30) errors.Add("video");
        if (!Path.IsPathFullyQualified(EvidenceDirectory)) errors.Add("evidenceDirectory");
        if (errors.Count>0) throw new ArgumentException("Invalid settings: "+string.Join(", ",errors));
    }
}

public sealed class EvidenceBuilder
{
    internal Settings Options {get;private set;}
    internal HashSet<string> Protected {get;}=new(StringComparer.Ordinal);
    internal EvidenceBuilder(Settings settings) => Options=settings;
    private EvidenceBuilder Set(Settings settings){Options=settings;return this;}
    public EvidenceBuilder ScreenshotOnFailure(bool enabled=true)=>Set(Options with {ScreenshotOnFailure=enabled});
    public EvidenceBuilder VideoOnFailure()=>Set(Options with {Video=Recording.OnFailure});
    public EvidenceBuilder AlwaysRecordVideo()=>Set(Options with {Video=Recording.Always});
    public EvidenceBuilder DisableVideo()=>Set(Options with {Video=Recording.Off});
    public EvidenceBuilder Directory(string path)=>Set(Options with {EvidenceDirectory=path});
    public EvidenceBuilder Required(bool required)=>Set(Options with {EvidenceRequired=required});
    public EvidenceBuilder FramesPerSecond(int count)=>Set(Options with {FramesPerSecond=count});
    public EvidenceBuilder QueueCapacity(int frames)=>Set(Options with {QueueCapacity=frames});
    public EvidenceBuilder FinalizeWithin(TimeSpan time)=>Set(Options with {FinalizationTimeoutMs=checked((int)time.TotalMilliseconds)});
    public EvidenceBuilder Mask(params string[] automationIds)
    {
        foreach (var id in automationIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            Protected.Add(id.TrimStart('#'));
        }
        return this;
    }
}
