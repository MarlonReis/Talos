using System.Threading.Channels;

namespace TalosStep;

internal sealed class RecordingSession
{
    private readonly record struct QueuedFrame(TimeSpan At,byte[] Bytes);
    private readonly Settings _options;
    private readonly IFrameEncoder _encoder;
    private readonly IVideoVerifier _verifier;
    private readonly CancellationTokenSource _finalization=new();
    private readonly TimeProvider _clock;
    private readonly string _folder;
    private readonly long _start;
    private readonly Channel<QueuedFrame> _queue;
    private readonly CancellationTokenSource _stop=new();
    private readonly Func<CancellationToken,Task<byte[]>> _capture;
    private readonly List<(TimeSpan At,string Path)> _frames=[];
    private readonly Task _reader;
    private readonly Task _producer;
    private int _dropped;
    public int Dropped=>_dropped;
    /// <summary>Milliseconds since the recording started, on the monotonic clock. The step log uses it to find a step in the video.</summary>
    public double ElapsedMs=>_clock.GetElapsedTime(_start).TotalMilliseconds;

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
                catch(Exception) when(!_stop.IsCancellationRequested){ Interlocked.Increment(ref _dropped); }
                await Task.Delay(TimeSpan.FromSeconds(1d/_options.FramesPerSecond),_clock,_stop.Token).ConfigureAwait(false);
            }
        }
        // Only the stop token is awaited outside the guarded capture, so a cancellation here always means "stop".
        catch(OperationCanceledException) { }
        finally {_queue.Writer.TryComplete();}
    }

    private async Task WriteFramesAsync()
    {
        await foreach(var frame in _queue.Reader.ReadAllAsync(_finalization.Token).ConfigureAwait(false))
            await StoreAsync(frame.At,frame.Bytes).ConfigureAwait(false);
    }

    /// <summary>Keeps a frame only when its timestamp is later than the one before it, so timestamps always increase.</summary>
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
    private async Task CaptureLastAsync()
    {
        try
        {
            var bytes=await _capture(_finalization.Token).ConfigureAwait(false);
            await StoreAsync(_clock.GetElapsedTime(_start),bytes).ConfigureAwait(false);
        }
        catch(Exception ex) when(ex is not OperationCanceledException) { Interlocked.Increment(ref _dropped); }
    }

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
