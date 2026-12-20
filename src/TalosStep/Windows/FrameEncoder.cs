using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace TalosStep;

/// <summary>Turns masked still frames into one MP4 file. It does not decide whether the result is good. A verifier does.</summary>
internal interface IFrameEncoder
{
    Task EncodeAsync(IReadOnlyList<(TimeSpan At,string Path)> frames,TimeSpan end,string temporary,CancellationToken token);
}

/// <summary>Decides whether a finished recording may be called complete. A file that fails here is never kept.</summary>
internal interface IVideoVerifier
{
    Task VerifyAsync(string path,CancellationToken token);
}

/// <summary>The MP4 and H.264 support of the host, checked before the first action.</summary>
internal static class VideoFormat
{
    internal static void EnsureSupported(MediaEncodingProfile? profile)
    {
        if(profile?.Video==null) throw new InfrastructureException("EvidenceUnavailable: video format unsupported.");
    }

    internal static void EnsureSupported()=>EnsureSupported(MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p));
}

internal sealed class FrameEncoder : IFrameEncoder
{
    private static readonly TimeSpan _shortestClip=TimeSpan.FromMilliseconds(34);

    // A clip shorter than one frame at 30 fps would be dropped by the encoder.
    internal static TimeSpan ClipLength(TimeSpan start,TimeSpan next)=>TimeSpan.FromTicks(Math.Max((next-start).Ticks,_shortestClip.Ticks));

    internal static void EnsureRendered(TranscodeFailureReason status)
    {
        if(status!=TranscodeFailureReason.None) throw new InfrastructureException("EvidenceUnavailable: video encoding failed.");
    }

    public async Task EncodeAsync(IReadOnlyList<(TimeSpan At,string Path)> frames,TimeSpan end,string temporary,CancellationToken token)
    {
        var composition=new MediaComposition();
        for(int i=0;i<frames.Count;i++)
        {
            var duration=ClipLength(frames[i].At,i+1<frames.Count ? frames[i+1].At : end);
            var file=await StorageFile.GetFileFromPathAsync(frames[i].Path).AsTask(token).ConfigureAwait(false);
            var clip=await MediaClip.CreateFromImageFileAsync(file,duration).AsTask(token).ConfigureAwait(false);
            composition.Clips.Add(clip);
        }
        await File.WriteAllBytesAsync(temporary,Array.Empty<byte>(),token).ConfigureAwait(false);
        var target=await StorageFile.GetFileFromPathAsync(temporary).AsTask(token).ConfigureAwait(false);
        var profile=MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
        var status=await composition.RenderToFileAsync(target,MediaTrimmingPreference.Precise,profile).AsTask(token).ConfigureAwait(false);
        composition.Clips.Clear();
        EnsureRendered(status);
    }
}

/// <summary>Opens the finished file again and decodes its first frame. A recording passes only when it has a positive duration and a frame.</summary>
internal sealed class VideoVerifier : IVideoVerifier
{
    internal static void EnsurePlayable(TimeSpan duration,ulong thumbnailSize)
    {
        if(duration<=TimeSpan.Zero || thumbnailSize==0) throw new InfrastructureException("EvidenceUnavailable: invalid recording.");
    }

    public async Task VerifyAsync(string path,CancellationToken token)
    {
        try
        {
            var target=await StorageFile.GetFileFromPathAsync(path).AsTask(token).ConfigureAwait(false);
            var verification=new MediaComposition();
            var encoded=await MediaClip.CreateFromFileAsync(target).AsTask(token).ConfigureAwait(false);
            verification.Clips.Add(encoded);
            using var sample=await verification.GetThumbnailAsync(TimeSpan.Zero,160,90,VideoFramePrecision.NearestFrame)
                .AsTask(token).ConfigureAwait(false);
            EnsurePlayable(verification.Duration,sample.Size);
            verification.Clips.Clear();
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            throw new InfrastructureException("EvidenceUnavailable: invalid recording.",ex);
        }
    }
}
