using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TalosStep;

/// <summary>
/// One line of <c>steps.jsonl</c>. It records what ran and where it came from, never what was typed or read. The video offset is the time since the
/// recording started, so the step can be found in <c>recording.mp4</c>.
/// </summary>
/// <param name="Order">The position of the step, starting at 1.</param>
/// <param name="Utc">When the step started, in UTC.</param>
/// <param name="Operation">What the step did.</param>
/// <param name="Selector">The selector, or <c>[redacted]</c>.</param>
/// <param name="Origin">Where the step came from, without its free text.</param>
/// <param name="DurationMs">How long the step took, in milliseconds.</param>
/// <param name="State"><c>Passed</c>, or the type name of the failure.</param>
/// <param name="VideoOffsetMs">The position of the step in the recording, in milliseconds, or null without a recording.</param>
internal sealed record StepRecord(int Order,DateTimeOffset Utc,Operation Operation,string Selector,StepOrigin Origin,double DurationMs,
    string State,double? VideoOffsetMs);

/// <summary>Builds the two text files of an attempt. It decides what may be written and has no access to input values or window text.</summary>
internal sealed class EvidenceReport
{
    /// <summary>The format of both files: camel case names, enum names as text and no null values.</summary>
    private static readonly JsonSerializerOptions _json=new(JsonSerializerDefaults.Web)
    {
        Converters={new JsonStringEnumConverter()},
        DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull
    };
    /// <summary>Matches an automation ID made only of letters and underscores, which cannot hold a number such as a document ID.</summary>
    private static readonly Regex _plainSelector=new(@"^#[A-Za-z_]{1,64}$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    /// <summary>The steps so far, in order.</summary>
    private readonly List<StepRecord> _steps=[];

    /// <summary>The steps so far, in order.</summary>
    internal IReadOnlyList<StepRecord> Steps=>_steps;

    /// <summary>Adds the record of a step that ended.</summary>
    /// <param name="step">The record. Its selector and origin must already be safe.</param>
    internal void Add(StepRecord step)=>_steps.Add(step);

    /// <summary>A selector is logged only when it is a plain automation ID that was not declared protected. Every other selector is replaced.</summary>
    /// <param name="selector">The selector of the command.</param>
    /// <param name="declared">The automation IDs that the suite protects.</param>
    /// <returns>The selector, or <c>[redacted]</c>.</returns>
    internal static string SafeSelector(string selector,IReadOnlyCollection<string> declared)=>
        selector.StartsWith('#') && !declared.Contains(selector[1..]) && _plainSelector.IsMatch(selector) ? selector : "[redacted]";

    /// <summary>The origin of a step with its text replaced by the operation name, because free text may hold a secret. The source is a file name only.</summary>
    /// <param name="command">The command that ran.</param>
    /// <returns>An origin that is safe to write.</returns>
    internal static StepOrigin SafeOrigin(Command command)=>
        command.Origin with {Text=command.Operation.ToString(),Source=Path.GetFileName(command.Origin.Source)};

    /// <summary>Creates the content of <c>steps.jsonl</c>.</summary>
    /// <returns>UTF-8 text with one JSON object on each line.</returns>
    internal byte[] StepsJsonl()=>System.Text.Encoding.UTF8.GetBytes(string.Concat(_steps.Select(step=>JsonSerializer.Serialize(step,_json)+"\n")));

    /// <summary>Creates the content of <c>manifest.json</c>.</summary>
    /// <param name="attempt">The identity of the attempt.</param>
    /// <param name="status">How the attempt ended.</param>
    /// <param name="version">The file version of the application, or null.</param>
    /// <param name="phases">The events of the lifecycle.</param>
    /// <param name="files">The names of the files that exist.</param>
    /// <param name="video">What happened to the recording.</param>
    /// <param name="droppedFrames">The number of frames that were not kept.</param>
    /// <param name="warnings">The secondary problems.</param>
    /// <param name="failure">The type name of the first failure, or null.</param>
    /// <returns>UTF-8 text with one JSON object.</returns>
    internal byte[] Manifest(AttemptId attempt,Outcome status,string? version,IReadOnlyList<LifecycleEvent> phases,
        IReadOnlyList<string> files,VideoState video,int droppedFrames,IReadOnlyList<string> warnings,string? failure)=>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            attempt,status,version,phases,files,
            video=new {state=video,file=video==VideoState.Retained ? "recording.mp4" : null},
            droppedFrames,warnings,failure
        },_json);
}
