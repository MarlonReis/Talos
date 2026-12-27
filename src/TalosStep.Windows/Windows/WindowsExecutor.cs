using System.Diagnostics;

namespace TalosStep;

/// <summary>
/// Runs one plan on the desktop. This type only orders the work: it launches through the lifecycle, drives the window and asks the evidence parts
/// to capture, mask, encode, keep and publish. Each of those parts has its own type and its own tests.
/// </summary>
/// <param name="settings">The checked settings of the suite.</param>
/// <param name="arguments">The command-line arguments of the application.</param>
/// <param name="attach">True to use a window that is already open.</param>
/// <param name="lifecycle">What runs around the application.</param>
/// <param name="masks">The automation IDs of the controls to hide.</param>
/// <param name="clock">The source of time.</param>
/// <param name="wait">Chooses the pause between two queries, or null for the default.</param>
/// <remarks>
/// <para>The order of one attempt:</para>
/// <code language="text">
/// validate --> reserve desktop --> create folder --> lifecycle: open window --> preflight capture --> steps
///                                                                                                      |
/// manifest.json &lt;-- keep or drop evidence &lt;-- close application &lt;-- last picture and video &lt;-----------+
/// </code>
/// </remarks>
internal sealed class WindowsExecutor(Settings settings,string[] arguments,bool attach,
    ApplicationLifecycle lifecycle,string[] masks,TimeProvider clock,IWaitStrategy? wait=null) : IPlanExecutor
{
    /// <summary>Receives each step and each lifecycle event while the attempt runs, or null.</summary>
    internal IRunObserver? Observer {get;init;}
    /// <summary>Creates the video.</summary>
    internal IFrameEncoder Encoder {get;init;}=new FrameEncoder();
    /// <summary>Checks the video.</summary>
    internal IVideoVerifier Verifier {get;init;}=new VideoVerifier();
    /// <summary>Creates the image files.</summary>
    internal IImageEncoder Images {get;init;}=new PngImageEncoder();
    /// <summary>Hides the protected parts of a frame.</summary>
    internal IFrameMasker Masker {get;init;}=new BlackoutMasker();
    /// <summary>Reads and writes the disk.</summary>
    internal IEvidenceFiles Files {get;init;}=new PhysicalEvidenceFiles();
    /// <summary>Tells whether this process can still drive a window.</summary>
    internal WorkerHealth Health {get;init;}=WorkerHealth.Shared;

    /// <inheritdoc/>
    public async Task<RunResult> ExecuteAsync(AttemptId attempt,IReadOnlyList<Command> commands,CancellationToken token)
    {
        List<StepEvent> steps=[];
        List<LifecycleEvent> phases=[];
        List<string> warnings=[];
        List<string> files=[];
        var report=new EvidenceReport();
        Exception? error=null;
        // AttemptId uses '/' separators. Windows Runtime file APIs reject mixed separators, so normalize once.
        var store=new EvidenceStore(Path.GetFullPath(Path.Combine(settings.EvidenceDirectory,attempt.ToString())),Files);
        string temporary=store.PathOf(".pending.mp4");
        string? manifest=null;
        int dropped=0;
        string? version=null;
        byte[]? lastFrame=null;
        bool recorded=false;
        bool created=false;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMilliseconds(settings.AttemptTimeoutMs),clock);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,timeout.Token);
        var notifier=RunNotifier.For(Observer,attempt,clock);
        notifier?.AttemptStarted();
        void Report(LifecycleEvent phase)
        {
            phases.Add(phase);
            notifier?.PhaseChanged(new(phase.Phase,phase.Order,phase.State,phase.Duration.TotalMilliseconds,phase.FileName,phase.ProcessId,phase.ExitCode,phase.Cause));
        }
        void Record(Exception ex)
        {
            if(error==null) error=ex;
            else warnings.Add(ex.GetType().Name);
        }
        // A problem with the evidence never replaces the first failure. It is added to it. Without a failure it fails the attempt only when the evidence is required.
        void MediaProblem(Exception cause)
        {
            var problem=EvidenceProblem.From(cause);
            warnings.Add(EvidenceProblem.Code);
            if(error!=null) EvidenceProblem.Attach(error,problem);
            else if(settings.EvidenceRequired) error=problem;
        }
        async Task TestAsync(int? pid,CancellationToken ct)
        {
            using var driver=new WindowDriver(settings,pid);
            await driver.OpenAsync(clock,ct).ConfigureAwait(false);
            var engine=new PollingEngine(clock,TimeSpan.FromMilliseconds(settings.PollMs),wait);
            // The video shares what it learned about the window with the other pictures. Only a picture that a step asked for waits for a slow part.
            var parts=new CheckedParts(clock);
            async Task<byte[]> Capture(bool patient,CancellationToken cancel)
            {
                var frame=await driver.CaptureAsync((handle,owner)=>WindowCapture.Grab(handle,owner,masks,Masker,parts,patient),cancel).ConfigureAwait(false);
                return Images.Encode(frame);
            }
            RecordingSession? video=null;
            try
            {
                bool media=settings.ScreenshotOnFailure || settings.Video!=Recording.Off ||
                    commands.Any(c=>c.Operation==Operation.Screenshot);
                if(media)
                {
                    try
                    {
                        store.EnsureSpace(settings.Video!=Recording.Off ? EvidenceStore.VideoSpace : EvidenceStore.ScreenshotSpace);
                        _=await Capture(true,ct).ConfigureAwait(false);
                        if(settings.Video!=Recording.Off)
                        {
                            VideoFormat.EnsureSupported();
                            video=new RecordingSession(settings,clock,store.Folder,cancel=>Capture(false,cancel),Encoder,Verifier);
                        }
                    }
                    catch(Exception ex) when (!ct.IsCancellationRequested)
                    {
                        MediaProblem(ex);
                        if(settings.EvidenceRequired) throw new InfrastructureException("Capture preflight failed.",ex);
                    }
                }

                foreach(var cmd in commands)
                {
                    ct.ThrowIfCancellationRequested();
                    var start=clock.GetTimestamp();
                    var utc=clock.GetUtcNow();
                    double? offset=video?.ElapsedMs;
                    string state="Passed";
                    // Log step provenance only. Never serialize input values, free text or arbitrary UI names.
                    var origin=EvidenceReport.SafeOrigin(cmd);
                    var selector=EvidenceReport.SafeSelector(cmd.Selector,masks);
                    var limit=TimeSpan.FromMilliseconds(settings.StepTimeoutMs);
                    notifier?.StepStarted(new(steps.Count+1,utc,cmd.Operation,selector,origin,0,"Started"),
                        cmd.Fixture==null && cmd.Operation!=Operation.Screenshot ? limit : null,offset);
                    try
                    {
                        if(cmd.Fixture!=null) await cmd.Fixture(ct).ConfigureAwait(false);
                        else if(cmd.Operation==Operation.Screenshot)
                        {
                            string file="shot-"+cmd.Selector+".png";
                            var png=await Capture(true,ct).ConfigureAwait(false);
                            // A screenshot that cannot be stored is an evidence problem with a stable code, not a raw file system error.
                            try {store.Publish(file,png);}
                            catch(Exception ex) {throw EvidenceProblem.From(ex);}
                            files.Add(file);
                        }
                        else await engine.ExecuteAsync(driver,cmd,limit,ct).ConfigureAwait(false);
                    }
                    catch(Exception ex) {state=ex.GetType().Name;throw;}
                    finally
                    {
                        double elapsed=clock.GetElapsedTime(start).TotalMilliseconds;
                        steps.Add(new(steps.Count+1,utc,cmd.Operation,selector,origin,elapsed,state));
                        report.Add(new(steps.Count,utc,cmd.Operation,selector,origin,elapsed,state,offset));
                        notifier?.StepFinished(steps[^1],offset);
                    }
                }
            }
            catch(Exception ex){Record(ex);throw;}
            finally
            {
                if(settings.ScreenshotOnFailure)
                {
                    using var deadline=new CancellationTokenSource(settings.FinalizationTimeoutMs);
                    try {lastFrame=await Capture(false,deadline.Token).ConfigureAwait(false);}
                    catch(Exception ex){if(error!=null) MediaProblem(ex);}
                }
                if(video!=null)
                {
                    try { await video.FinishAsync(temporary).ConfigureAwait(false);recorded=true; }
                    catch(Exception ex){MediaProblem(ex);}
                    dropped=video.Dropped;
                }
            }
        }

        try
        {
            token.ThrowIfCancellationRequested();
            if(!attach)
            {
                lifecycle.ValidateLaunch(settings.Application!,arguments);
                version=FileVersionInfo.GetVersionInfo(settings.Application!).FileVersion;
            }
            Health.Check();
            using var lease=Desktop.Reserve();
            store.Create();
            created=true;
            if(attach) await TestAsync(null,linked.Token).ConfigureAwait(false);
            else await lifecycle.RunAsync(settings.Application!,arguments,(pid,ct)=>TestAsync(pid,ct),linked.Token,Report).ConfigureAwait(false);
        }
        catch(Exception ex)
        {
            if(phases.Any(p=>p.State=="ExitUnconfirmed")) Health.Quarantine();
            if(!ReferenceEquals(error,ex)) Record(ex);
            if(ex.Data["SecondaryErrors"] is Exception[] secondary)
                warnings.AddRange(secondary.Select(x=>x.GetType().Name));
        }
        if(error is OperationCanceledException && !token.IsCancellationRequested)
            error=new TimeoutException("Attempt deadline exceeded.",error);

        Outcome Status()=>OutcomeMap.From(error);
        if(created)
        {
            try
            {
                // The decision is made here, after every command and the whole cleanup. A video is never made after the fact.
                var keep=RetentionPolicy.Decide(settings.ScreenshotOnFailure,settings.Video,error!=null,lastFrame!=null,recorded);
                if(error!=null && settings.ScreenshotOnFailure && lastFrame==null) warnings.Add("FailureScreenshotUnavailable");
                if(keep.FailureScreenshot)
                {
                    store.Publish("failure.png",lastFrame!);
                    files.Add("failure.png");
                }
                if(keep.Video)
                {
                    store.Promote(temporary,"recording.mp4");
                    files.Add("recording.mp4");
                }
                store.Discard(temporary);
                store.Publish("steps.jsonl",report.StepsJsonl());
                files.Add("steps.jsonl");
                var state=RetentionPolicy.StateOf(settings.Video,recorded,keep.Video);
                store.Publish("manifest.json",report.Manifest(attempt,Status(),version,phases,files,state,dropped,warnings,error?.GetType().Name));
                manifest=store.PathOf("manifest.json");
            }
            catch(Exception ex)
            {
                // A full disk is a problem with the evidence. It never replaces the first failure, and it only fails a passing attempt when evidence is required.
                if(EvidenceProblem.IsDiskFull(ex)) MediaProblem(ex);
                else Record(ex);
            }
            finally
            {
                try { store.Discard(temporary); }
                catch(Exception ex){Record(ex);}
            }
        }
        var result=new RunResult(attempt,Status(),steps,manifest,error,warnings);
        notifier?.AttemptFinished(result);
        return result;
    }
}
