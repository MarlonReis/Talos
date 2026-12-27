using System.Threading.Channels;

namespace TalosStep;

/// <summary>
/// Records the test window from its creation until <see cref="FinishAsync"/>. A frame that cannot be taken or stored is dropped and
/// counted. It never slows down the test.
/// </summary>
/// <remarks>
/// <para>Two loops joined by a bounded queue:</para>
/// <code language="text">
/// capture --> encode PNG --> queue (full: drop) --> write to .frames --> FinishAsync --> MP4 --> verify
/// </code>
/// </remarks>
internal sealed class RecordingSession
{
    /// <summary>A frame that waits to be written.</summary>
    /// <param name="At">The time since the recording started.</param>
    /// <param name="Bytes">The PNG file.</param>
    private readonly record struct QueuedFrame(TimeSpan At,byte[] Bytes);
    /// <summary>The frame rate, the queue size and the time limit.</summary>
    private readonly Settings _options;
    /// <summary>Creates the video.</summary>
    private readonly IFrameEncoder _encoder;
    /// <summary>Checks the video.</summary>
    private readonly IVideoVerifier _verifier;
    /// <summary>Ends everything when the finalization limit runs out.</summary>
    private readonly CancellationTokenSource _finalization=new();
    /// <summary>The source of time.</summary>
    private readonly TimeProvider _clock;
    /// <summary>The folder of the frames. It is deleted at the end.</summary>
    private readonly string _folder;
    /// <summary>The timestamp at which the recording started.</summary>
    private readonly long _start;
    /// <summary>The frames that wait to be written.</summary>
    private readonly Channel<QueuedFrame> _queue;
    /// <summary>Ends the capture of new frames.</summary>
    private readonly CancellationTokenSource _stop=new();
    /// <summary>Takes one masked picture and returns it as PNG.</summary>
    private readonly Func<CancellationToken,Task<byte[]>> _capture;
    /// <summary>The frames on disk, in order.</summary>
    private readonly List<(TimeSpan At,string Path)> _frames=[];
    /// <summary>The loop that writes frames.</summary>
    private readonly Task _reader;
    /// <summary>The loop that takes frames.</summary>
    private readonly Task _producer;
    /// <summary>The number of frames that were not kept.</summary>
    private int _dropped;
    /// <summary>The number of frames that were not kept. The manifest reports it.</summary>
    public int Dropped=>_dropped;
    /// <summary>Milliseconds since the recording started, on the monotonic clock. The step log uses it to find a step in the video.</summary>
    public double ElapsedMs=>_clock.GetElapsedTime(_start).TotalMilliseconds;

    /// <summary>Starts to record at once.</summary>
    /// <param name="options">The frame rate, the queue size and the time limit.</param>
    /// <param name="clock">The source of time.</param>
    /// <param name="folder">The folder of the attempt.</param>
    /// <param name="capture">Takes one masked picture and returns it as PNG.</param>
    /// <param name="encoder">Creates the video.</param>
    /// <param name="verifier">Checks the video.</param>
    public RecordingSession(Settings options,TimeProvider clock,string folder,Func<CancellationToken,Task<byte[]>> capture,IFrameEncoder encoder,IVideoVerifier verifier)
    {
        _options=options;
        _encoder=encoder;
        _verifier=verifier;
        _clock=clock;
        _capture=capture;
        _folder=Directory.CreateDirectory(Path.Combine(folder,".frames")).FullName;
        _start=clock.GetTimestamp();
        _queue=Channel.CreateBounded<QueuedFrame>(options.QueueCapacity);
        _reader=WriteFramesAsync();
        _producer=RecordAsync();
    }

    /// <summary>Takes frames at the configured rate until the recording stops.</summary>
    /// <returns>A task that ends when the recording stops.</returns>
    private async Task RecordAsync()
    {
        try
        {
            // The pause at the end ends the loop, because it stops at once when the recording stops.
            while(true)
            {
                try
                {
                    var bytes=await _capture(_stop.Token).WaitAsync(_stop.Token).ConfigureAwait(false);
                    if(!_queue.Writer.TryWrite(new(_clock.GetElapsedTime(_start),bytes))) Interlocked.Increment(ref _dropped);
                }
                // A frame that is refused while the recording stops is only one more dropped frame.
                catch(Exception ex) when(ex is not OperationCanceledException || !_stop.IsCancellationRequested){ Interlocked.Increment(ref _dropped); }
                await Task.Delay(TimeSpan.FromSeconds(1d/_options.FramesPerSecond),_clock,_stop.Token).ConfigureAwait(false);
            }
        }
        // Only the stop token is awaited outside the guarded capture, so a cancellation here always means "stop".
        catch(OperationCanceledException) { }
        finally {_queue.Writer.TryComplete();}
    }

    /// <summary>Writes the frames of the queue until it is complete.</summary>
    /// <returns>A task that ends after the last frame.</returns>
    private async Task WriteFramesAsync()
    {
        await foreach(var frame in _queue.Reader.ReadAllAsync(_finalization.Token).ConfigureAwait(false))
            await StoreAsync(frame.At,frame.Bytes).ConfigureAwait(false);
    }

    /// <summary>Keeps a frame only when its timestamp is later than the one before it, so timestamps always increase.</summary>
    /// <param name="at">The time since the recording started.</param>
    /// <param name="bytes">The PNG file.</param>
    /// <returns>A task that ends when the frame was written or dropped.</returns>
    private async Task StoreAsync(TimeSpan at,byte[] bytes)
    {
        if(_frames.Count>0 && at<=_frames[^1].At) {Interlocked.Increment(ref _dropped);return;}
        string path=Path.Combine(_folder,$"{_frames.Count:D8}.png");
        await File.WriteAllBytesAsync(path,bytes,_finalization.Token).ConfigureAwait(false);
        _frames.Add((at,path));
    }

    /// <summary>
    /// A recording that stopped without one safe frame gets one last capture of the window as it is when recording ends. This is the end of the
    /// same recording, not a recording made afterwards. If that frame is refused too, the recording is refused.
    /// </summary>
    /// <returns>A task that ends when the frame was written or refused.</returns>
    private async Task CaptureLastAsync()
    {
        try
        {
            var bytes=await _capture(_finalization.Token).ConfigureAwait(false);
            await StoreAsync(_clock.GetElapsedTime(_start),bytes).ConfigureAwait(false);
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Interlocked.Increment(ref _dropped); }
    }

    /// <summary>Stops the recording, creates the video and verifies it, all within the finalization limit. The frames are always deleted.</summary>
    /// <param name="temporary">The full path of the video to write.</param>
    /// <returns>A task that ends when the video was accepted.</returns>
    /// <exception cref="InfrastructureException">There is no safe frame, or the video is not valid.</exception>
    /// <exception cref="OperationCanceledException">The finalization limit ran out.</exception>
    public async Task FinishAsync(string temporary)
    {
        _finalization.CancelAfter(_options.FinalizationTimeoutMs);
        _stop.Cancel();
        try
        {
            await Task.WhenAll(_producer,_reader).ConfigureAwait(false);
            if(_frames.Count==0) await CaptureLastAsync().ConfigureAwait(false);
            if(_frames.Count==0) throw new InfrastructureException("EvidenceUnavailable: no safe frames.");
            var token=_finalization.Token;
            var end=_clock.GetElapsedTime(_start);
            await _encoder.EncodeAsync(_frames,end,temporary,token).ConfigureAwait(false);
            await _verifier.VerifyAsync(temporary,token).ConfigureAwait(false);
        }
        finally
        {
            _stop.Dispose();
            _finalization.Dispose();
            if(Directory.Exists(_folder)) Directory.Delete(_folder,true);
        }
    }
}
