using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;

namespace TalosStep;

/// <summary>When a video of the test window is kept. A video is always recorded from the start and kept or dropped at the end.</summary>
public enum Recording
{
    /// <summary>Nothing is recorded. This is the default.</summary>
    Off,
    /// <summary>The video is kept only when the attempt does not pass.</summary>
    OnFailure,
    /// <summary>The video is always kept.</summary>
    Always,
}

/// <summary>
/// The settings of a suite, with the values that are really in use. Read them from <see cref="Suite.Options"/> and change them with
/// <see cref="SuiteBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// A value out of its range is not corrected. <see cref="SuiteBuilder.Build"/> refuses it with <see cref="ArgumentException"/> and
/// names it in the message.
/// </para>
/// <para>Each source overrides only the values it names:</para>
/// <code language="text">
/// defaults --> talosstep.json --> TALOSSTEP_* variables --> fluent calls
/// (weakest)                                                 (strongest)
/// </code>
/// <para>
/// <b>Tip:</b> Keep in <c>talosstep.json</c> what is the same for everybody, and use variables for what changes on one machine or CI
/// job.
/// </para>
/// </remarks>
/// <example>
/// A <c>talosstep.json</c> file in the working directory, shown here as text.
/// <code language="csharp">
/// string json = """
///     { "mainWindow": "XML Validator", "stepTimeoutMs": 12000, "video": "OnFailure" }
///     """;
/// File.WriteAllText("talosstep.json", json);
/// var builder = Talos.Configure();   // reads the file
/// </code>
/// </example>
public sealed record Settings
{
    /// <summary>The absolute path of the <c>.exe</c> file to test. JSON <c>application</c>, variable <c>TALOSSTEP_APPLICATION</c>.</summary>
    public string? Application {get;init;}

    /// <summary>The exact title of the main window. JSON <c>mainWindow</c>, variable <c>TALOSSTEP_MAIN_WINDOW</c>.</summary>
    public string? MainWindow {get;init;}

    /// <summary>
    /// The selector of a control that shows that the window is ready, or null. JSON <c>readyControl</c>, variable
    /// <c>TALOSSTEP_READY_CONTROL</c>.
    /// </summary>
    public string? ReadyControl {get;init;}

    /// <summary>
    /// The time to find the main window, in milliseconds. From 1 to 86400000, which is 24 hours. The default is 30000. JSON
    /// <c>openTimeoutMs</c>, variable <c>TALOSSTEP_OPEN_TIMEOUT_MS</c>.
    /// </summary>
    public int OpenTimeoutMs {get;init;}=30000;

    /// <summary>
    /// The time of one step with its retries, in milliseconds. From 1 to 86400000, which is 24 hours. The default is 10000. JSON
    /// <c>stepTimeoutMs</c>, variable <c>TALOSSTEP_STEP_TIMEOUT_MS</c>.
    /// </summary>
    public int StepTimeoutMs {get;init;}=10000;

    /// <summary>
    /// The time of the whole attempt, in milliseconds. From 1 to 86400000, which is 24 hours. The default is 120000. JSON
    /// <c>attemptTimeoutMs</c>, variable <c>TALOSSTEP_ATTEMPT_TIMEOUT_MS</c>.
    /// </summary>
    public int AttemptTimeoutMs {get;init;}=120000;

    /// <summary>
    /// The pause between two queries, from 1 to 200 milliseconds. The default is 150. JSON <c>pollMs</c>, variable
    /// <c>TALOSSTEP_POLL_MS</c>.
    /// </summary>
    public int PollMs {get;init;}=150;

    /// <summary>
    /// True to keep a picture of a failed attempt. The default is false. JSON <c>screenshotOnFailure</c>, variable
    /// <c>TALOSSTEP_SCREENSHOT_ON_FAILURE</c>.
    /// </summary>
    public bool ScreenshotOnFailure {get;init;}

    /// <summary>When a video is kept. The default is <see cref="Recording.Off"/>. JSON <c>video</c>, variable <c>TALOSSTEP_VIDEO</c>.</summary>
    public Recording Video {get;init;}

    /// <summary>
    /// True when missing evidence fails an attempt that would pass. The default is true. JSON <c>evidenceRequired</c>, variable
    /// <c>TALOSSTEP_EVIDENCE_REQUIRED</c>.
    /// </summary>
    public bool EvidenceRequired {get;init;}=true;

    /// <summary>
    /// The absolute root folder of the evidence. The default is <c>artifacts/evidence</c> in the working directory. JSON
    /// <c>evidenceDirectory</c>, variable <c>TALOSSTEP_EVIDENCE_DIRECTORY</c>.
    /// </summary>
    public string EvidenceDirectory {get;init;}=Path.GetFullPath("artifacts/evidence");

    /// <summary>
    /// The frames recorded in each second, from 1 to 30. The default is 4. JSON <c>framesPerSecond</c>, variable
    /// <c>TALOSSTEP_FRAMES_PER_SECOND</c>.
    /// </summary>
    public int FramesPerSecond {get;init;}=4;

    /// <summary>
    /// The frames that can wait to be written, from 1 to 64. The default is 8. JSON <c>queueCapacity</c>, variable
    /// <c>TALOSSTEP_QUEUE_CAPACITY</c>.
    /// </summary>
    public int QueueCapacity {get;init;}=8;

    /// <summary>
    /// The time to finish the video or the last picture, in milliseconds. From 1 to 86400000, which is 24 hours. The default is 30000.
    /// JSON <c>finalizationTimeoutMs</c>, variable <c>TALOSSTEP_FINALIZATION_TIMEOUT_MS</c>.
    /// </summary>
    public int FinalizationTimeoutMs {get;init;}=30000;

    /// <summary>Reads the settings file and the environment variables. It does not check ranges. See <see cref="Validate"/>.</summary>
    /// <param name="path">The settings file, or null for an optional <c>talosstep.json</c> in the working directory.</param>
    /// <returns>The settings before any fluent call.</returns>
    /// <exception cref="JsonException">The file is malformed or has an unknown key.</exception>
    /// <exception cref="InvalidDataException">The file holds only <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A variable cannot be read. The message names every one of them.</exception>
    internal static Settings Read(string? path)
    {
        path=path??Path.GetFullPath("talosstep.json");
        return Read(File.Exists(path) ? File.ReadAllText(path) : null,Environment.GetEnvironmentVariable);
    }

    /// <summary>Reads settings from a text and from variables given by the caller. An editor uses it to show what a test will read.</summary>
    /// <param name="json">The content of the settings file, or null when there is no file.</param>
    /// <param name="variable">Returns the value of an environment variable, or null.</param>
    /// <returns>The settings before any fluent call.</returns>
    /// <exception cref="JsonException">The text is malformed or has an unknown key.</exception>
    /// <exception cref="InvalidDataException">The text holds only <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A variable cannot be read. The message names every one of them.</exception>
    internal static Settings Read(string? json,Func<string,string?> variable)
    {
        var options=new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
            Converters={new JsonStringEnumConverter<Recording>(allowIntegerValues:false)}
        };
        var settings=json!=null ? JsonSerializer.Deserialize<Settings>(json,options)
            ?? throw new InvalidDataException("Settings cannot be null.") : new Settings();
        var errors=new List<string>();
        string? Env(string key) => variable("TALOSSTEP_"+key);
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
    /// <returns>The four limits.</returns>
    internal RunLimits ToLimits()=>new()
    {
        Open=TimeSpan.FromMilliseconds(OpenTimeoutMs),
        Step=TimeSpan.FromMilliseconds(StepTimeoutMs),
        Attempt=TimeSpan.FromMilliseconds(AttemptTimeoutMs),
        Poll=TimeSpan.FromMilliseconds(PollMs)
    };

    /// <summary>Checks every setting and reports all the problems together.</summary>
    /// <param name="attach">True when the suite uses a window that is already open.</param>
    /// <param name="injected">True when the suite does not use the desktop.</param>
    /// <exception cref="ArgumentException">At least one setting is invalid. The message has the JSON name of each one.</exception>
    internal void Validate(bool attach, bool injected)
    {
        var errors=new List<string>();
        void Check(params SettingField[] fields)
        {
            if (!fields.All(field=>field.Accepts(this))) errors.Add(fields[0].Name);
        }
        if (!attach && !injected || Application!=null) Check(SettingFields.Application);
        if (!injected) Check(SettingFields.MainWindow);
        Check(SettingFields.OpenTimeoutMs);
        Check(SettingFields.StepTimeoutMs);
        Check(SettingFields.AttemptTimeoutMs);
        Check(SettingFields.PollMs);
        Check(SettingFields.QueueCapacity);
        Check(SettingFields.FinalizationTimeoutMs);
        Check(SettingFields.Video,SettingFields.FramesPerSecond);
        Check(SettingFields.EvidenceDirectory);
        if (errors.Count>0) throw new ArgumentException("Invalid settings: "+string.Join(", ",errors));
    }
}

/// <summary>Chooses which pictures and videos a suite keeps. <see cref="SuiteBuilder.Evidence"/> creates it.</summary>
/// <remarks>
/// <para>Only the test window is captured, never the whole desktop. The capture checks for 32 MB of free disk space, or 256 MB with video.</para>
/// <para>The folder of one attempt:</para>
/// <code language="text">
/// {directory}/{runId}/{caseId}/attempt-01/
///     manifest.json      status, files and warnings. It is written last.
///     steps.jsonl        one line for each step, without typed text
///     failure.png        ScreenshotOnFailure
///     shot-{name}.png    CaptureScreenshot
///     recording.mp4      VideoOnFailure or AlwaysRecordVideo
/// </code>
/// <para>
/// <b>Tip:</b> <c>ScreenshotOnFailure().VideoOnFailure()</c> is a good start: a passing test keeps no picture and a failing one shows
/// what happened.
/// </para>
/// </remarks>
/// <example>
/// Keep evidence of failures and hide a field.
/// <code language="csharp">
/// var suite = Talos.Configure()
///     .Application(@"C:\QA\PayrollDemo.exe")
///     .MainWindow("XML Validator")
///     .Evidence(evidence => evidence.ScreenshotOnFailure().VideoOnFailure().Mask("XmlPath"))
///     .Build();
/// </code>
/// </example>
public sealed class EvidenceBuilder
{
    /// <summary>The settings with the changes made so far.</summary>
    internal Settings Options {get;private set;}

    /// <summary>The automation IDs to hide, without <c>#</c>.</summary>
    internal HashSet<string> Protected {get;}=new(StringComparer.Ordinal);

    /// <summary>Starts from the current settings of a suite.</summary>
    /// <param name="settings">The settings to change.</param>
    internal EvidenceBuilder(Settings settings) => Options=settings;

    /// <summary>Replaces the settings.</summary>
    /// <param name="settings">The changed settings.</param>
    /// <returns>This builder.</returns>
    private EvidenceBuilder Set(Settings settings){Options=settings;return this;}

    /// <summary>Keeps a picture of the window, <c>failure.png</c>, when an attempt does not pass.</summary>
    /// <param name="enabled">False to turn it off, for example when the settings file turns it on.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public EvidenceBuilder ScreenshotOnFailure(bool enabled=true)=>Set(Options with {ScreenshotOnFailure=enabled});

    /// <summary>Records every attempt and keeps <c>recording.mp4</c> only when it does not pass.</summary>
    /// <returns>This builder, so calls can be chained.</returns>
    public EvidenceBuilder VideoOnFailure()=>Set(Options with {Video=Recording.OnFailure});

    /// <summary>Records every attempt and always keeps <c>recording.mp4</c>.</summary>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks><b>Tip:</b> Videos use disk space quickly. Prefer <see cref="VideoOnFailure"/> in CI.</remarks>
    public EvidenceBuilder AlwaysRecordVideo()=>Set(Options with {Video=Recording.Always});

    /// <summary>Records nothing. This is the default.</summary>
    /// <returns>This builder, so calls can be chained.</returns>
    public EvidenceBuilder DisableVideo()=>Set(Options with {Video=Recording.Off});

    /// <summary>Sets the root folder of the evidence. Each attempt gets its own folder below it.</summary>
    /// <param name="path">An absolute path. It is checked by <see cref="SuiteBuilder.Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public EvidenceBuilder Directory(string path)=>Set(Options with {EvidenceDirectory=path});

    /// <summary>Decides what missing evidence does to a test that would pass.</summary>
    /// <param name="required">True, the default, to fail it with <see cref="InfrastructureException"/>. False to pass it with a warning.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks>
    /// A test that already failed keeps its own failure. The evidence problem is added to <c>Exception.Data["EvidenceProblems"]</c>.
    /// </remarks>
    public EvidenceBuilder Required(bool required)=>Set(Options with {EvidenceRequired=required});

    /// <summary>Sets how many frames are recorded in each second.</summary>
    /// <param name="count">From 1 to 30. The default is 4. It is checked by <see cref="SuiteBuilder.Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks><b>Tip:</b> Four frames are enough to follow a form. A higher number makes the test machine work more.</remarks>
    public EvidenceBuilder FramesPerSecond(int count)=>Set(Options with {FramesPerSecond=count});

    /// <summary>Sets how many frames can wait to be written. When the queue is full, new frames are dropped and counted in the manifest.</summary>
    /// <param name="frames">From 1 to 64. The default is 8. It is checked by <see cref="SuiteBuilder.Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public EvidenceBuilder QueueCapacity(int frames)=>Set(Options with {QueueCapacity=frames});

    /// <summary>Sets the time to finish the video or the last picture after the steps end.</summary>
    /// <param name="time">Above zero and at most 24 hours. The default is 30 seconds. It is checked by <see cref="SuiteBuilder.Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="OverflowException">The time does not fit in an <see cref="int"/> as milliseconds.</exception>
    public EvidenceBuilder FinalizeWithin(TimeSpan time)=>Set(Options with {FinalizationTimeoutMs=checked((int)time.TotalMilliseconds)});

    /// <summary>Hides controls in every picture and video. They are painted black in memory, before any file is written.</summary>
    /// <param name="automationIds">The automation IDs, with or without <c>#</c>. Several calls add up.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">An ID is blank.</exception>
    /// <remarks>
    /// <para>
    /// Password boxes, edit boxes, documents and controls with names such as <c>token</c> are hidden even without this call. Every
    /// declared control must exist when a picture is taken. Otherwise the picture is refused.
    /// </para>
    /// <para><b>Tip:</b> Text drawn on a custom surface cannot be found, so use synthetic data in tests.</para>
    /// </remarks>
    /// <example>
    /// Hide two fields.
    /// <code language="csharp">
    /// var builder = Talos.Configure().Evidence(evidence => evidence.ScreenshotOnFailure().Mask("Salary", "#AccountNumber"));
    /// </code>
    /// </example>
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
