using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TalosStep;

/// <summary>
/// One line of the event channel. It says what ran and where it came from. The sentence, the argument, what was read from the window and the
/// message of an exception have no place here, so they cannot be sent by mistake.
/// </summary>
/// <param name="Version">The version of this format.</param>
/// <param name="Attempt">The identity of the attempt.</param>
/// <param name="Sequence">The position in the attempt, starting at 1.</param>
/// <param name="Utc">When it happened, in UTC.</param>
/// <param name="Type">The kind of event, for example <c>stepStarted</c>.</param>
internal sealed record EventLine(int Version,AttemptId Attempt,long Sequence,DateTimeOffset Utc,string Type)
{
    /// <summary>The position of the step, or of the command in its phase.</summary>
    public int? Order {get;init;}
    /// <summary>The operation of the step.</summary>
    public string? Operation {get;init;}
    /// <summary>The selector after <see cref="EvidenceReport.SafeSelector"/>.</summary>
    public string? Selector {get;init;}
    /// <summary>The name of the feature file, without its folder.</summary>
    public string? Source {get;init;}
    /// <summary>The line of the step in the feature file.</summary>
    public int? Line {get;init;}
    /// <summary>The line of the examples row.</summary>
    public int? Row {get;init;}
    /// <summary>The state of the step or of the process, or the status of the attempt. A failure is the type name of its exception.</summary>
    public string? State {get;init;}
    /// <summary>How long it took, in milliseconds.</summary>
    public double? DurationMs {get;init;}
    /// <summary>The time limit of a step that started, in milliseconds.</summary>
    public double? LimitMs {get;init;}
    /// <summary>The position in the recording, in milliseconds.</summary>
    public double? VideoOffsetMs {get;init;}
    /// <summary>The phase of the lifecycle.</summary>
    public string? Phase {get;init;}
    /// <summary>The name of the file that ran, without its folder and its arguments.</summary>
    public string? FileName {get;init;}
    /// <summary>The process.</summary>
    public int? ProcessId {get;init;}
    /// <summary>The exit code.</summary>
    public int? ExitCode {get;init;}
    /// <summary>The fixed code of a known failure of the lifecycle.</summary>
    public string? Cause {get;init;}
    /// <summary>The full path of <c>manifest.json</c>, for the last event.</summary>
    public string? Manifest {get;init;}
    /// <summary>The number of events that were lost before this one, or null when none was.</summary>
    public int? Dropped {get;init;}
}

/// <summary>Turns the events of a suite into safe lines and sends them to a program that shows the run, such as an editor.</summary>
/// <param name="pipe">The connection.</param>
/// <param name="masks">The automation IDs that the suite protects.</param>
internal sealed class EventSender(EventPipe pipe,IReadOnlyCollection<string> masks) : IRunObserver
{
    /// <summary>The version of <see cref="EventLine"/>. A reader ignores a version that it does not know.</summary>
    internal const int Version=1;
    /// <summary>The environment variable with the name of the pipe. Without it nothing is sent.</summary>
    internal const string Variable="TALOSSTEP_EVENTS_PIPE";
    /// <summary>The format of the lines: camel case names and no null values.</summary>
    private static readonly JsonSerializerOptions _json=new(JsonSerializerDefaults.Web) {DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};
    /// <summary>One connection for each name, because all suites of a process share it.</summary>
    private static readonly ConcurrentDictionary<string,EventPipe> _pipes=new(StringComparer.Ordinal);

    /// <summary>Creates the sender of a suite.</summary>
    /// <param name="name">The value of <see cref="Variable"/>.</param>
    /// <param name="masks">The automation IDs that the suite protects.</param>
    /// <returns>The sender, or null when the variable has no value.</returns>
    internal static IRunObserver? From(string? name,IReadOnlyCollection<string> masks)=>
        string.IsNullOrWhiteSpace(name) ? null : new EventSender(_pipes.GetOrAdd(name,key=>new EventPipe(key)),masks);

    /// <inheritdoc/>
    public void Observe(RunEvent value)=>pipe.Send([..JsonSerializer.SerializeToUtf8Bytes(LineOf(value,masks),_json),(byte)'\n']);

    /// <summary>Copies only what may leave the process.</summary>
    /// <param name="value">The event.</param>
    /// <param name="masks">The automation IDs that the suite protects.</param>
    /// <returns>The line.</returns>
    internal static EventLine LineOf(RunEvent value,IReadOnlyCollection<string> masks)
    {
        var line=new EventLine(Version,value.Attempt,value.Sequence,value.Utc,JsonNamingPolicy.CamelCase.ConvertName(value.Kind.ToString()))
        {
            VideoOffsetMs=value.VideoOffsetMs,LimitMs=value.Limit?.TotalMilliseconds,Dropped=value.Dropped==0 ? null : value.Dropped
        };
        if(value.Step is {} step)
            line=line with
            {
                Order=step.Order,Operation=step.Operation.ToString(),Selector=EvidenceReport.SafeSelector(step.Selector,masks),
                Source=Path.GetFileName(step.Origin.Source),Line=step.Origin.Line,Row=step.Origin.Row,State=step.State,DurationMs=step.DurationMs
            };
        if(value.Phase is {} phase)
            line=line with
            {
                Phase=phase.Phase,Order=phase.Order,State=phase.State,DurationMs=phase.DurationMs,FileName=phase.FileName,
                ProcessId=phase.ProcessId,ExitCode=phase.ExitCode,Cause=phase.Cause
            };
        if(value.Result is {} result)
            line=line with {State=result.Status.ToString(),Manifest=result.Manifest,Cause=LifecycleCause.Of(result.Error)};
        return line;
    }
}

/// <summary>
/// The sending side of a named pipe of the current user. It connects at the first line. After one failure it is closed for the rest of the
/// process, so a missing reader costs the test nothing.
/// </summary>
/// <param name="name">The name of the pipe.</param>
internal sealed class EventPipe(string name)
{
    /// <summary>The time to connect and the time to write one line. Only the background task of the events waits.</summary>
    internal static readonly TimeSpan Patience=TimeSpan.FromMilliseconds(500);

    /// <summary>One line at a time, because several attempts can share the pipe.</summary>
    private readonly Lock _gate=new();
    /// <summary>The connection, or null before the first line and after a failure.</summary>
    private NamedPipeClientStream? _stream;
    /// <summary>True after a failure.</summary>
    private bool _closed;

    /// <summary>Sends one line.</summary>
    /// <param name="line">UTF-8 text that ends with a line feed.</param>
    /// <exception cref="IOException">Nobody reads the pipe.</exception>
    internal void Send(byte[] line)
    {
        lock(_gate)
        {
            if(_closed) throw new IOException("The event channel is closed.");
            try
            {
                if(_stream==null) _stream=Connect(name);
                using var limit=new CancellationTokenSource(Patience);
                _stream.WriteAsync(line,limit.Token).AsTask().GetAwaiter().GetResult();
            }
            catch(Exception ex)
            {
                _closed=true;
                _stream?.Dispose();
                throw new IOException("The event channel is closed.",ex);
            }
        }
    }

    /// <summary>Opens the pipe of the current user.</summary>
    /// <param name="name">The name of the pipe.</param>
    /// <returns>The open connection.</returns>
    private static NamedPipeClientStream Connect(string name)
    {
        var stream=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        try {stream.Connect(Patience);}
        catch {stream.Dispose();throw;}
        return stream;
    }
}
