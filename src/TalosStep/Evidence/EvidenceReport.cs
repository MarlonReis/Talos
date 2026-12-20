using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TalosStep;

/// <summary>
/// One line of <c>steps.jsonl</c>. It records what ran and where it came from, never what was typed or read. The video offset is the time since the
/// recording started, so the step can be found in <c>recording.mp4</c>.
/// </summary>
internal sealed record StepRecord(int Order,DateTimeOffset Utc,Operation Operation,string Selector,StepOrigin Origin,double DurationMs,
    string State,double? VideoOffsetMs);

/// <summary>Builds the two text files of an attempt. It decides what may be written and has no access to input values or window text.</summary>
internal sealed class EvidenceReport
{
    private static readonly JsonSerializerOptions _json=new(JsonSerializerDefaults.Web)
    {
        Converters={new JsonStringEnumConverter()},
        DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull
    };
    private static readonly Regex _plainSelector=new(@"^#[A-Za-z_]{1,64}$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private readonly List<StepRecord> _steps=[];

    internal IReadOnlyList<StepRecord> Steps=>_steps;

    internal void Add(StepRecord step)=>_steps.Add(step);

    /// <summary>A selector is logged only when it is a plain automation ID that was not declared protected. Every other selector is replaced.</summary>
    internal static string SafeSelector(string selector,IReadOnlyCollection<string> declared)=>
        selector.StartsWith('#') && !declared.Contains(selector[1..]) && _plainSelector.IsMatch(selector) ? selector : "[redacted]";

    /// <summary>The origin of a step with its text replaced by the operation name, because free text may hold a secret. The source is a file name only.</summary>
    internal static StepOrigin SafeOrigin(Command command)=>
        command.Origin with {Text=command.Operation.ToString(),Source=Path.GetFileName(command.Origin.Source)};

    internal byte[] StepsJsonl()=>System.Text.Encoding.UTF8.GetBytes(string.Concat(_steps.Select(step=>JsonSerializer.Serialize(step,_json)+"\n")));

    internal byte[] Manifest(AttemptId attempt,Outcome status,string? version,IReadOnlyList<LifecycleEvent> phases,
        IReadOnlyList<string> files,VideoState video,int droppedFrames,IReadOnlyList<string> warnings,string? failure)=>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            attempt,status,version,phases,files,
            video=new {state=video,file=video==VideoState.Retained ? "recording.mp4" : null},
            droppedFrames,warnings,failure
        },_json);
}
