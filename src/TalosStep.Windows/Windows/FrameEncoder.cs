using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace TalosStep;

/// <summary>Turns masked still frames into one MP4 file. It does not decide whether the result is good. A verifier does.</summary>
internal interface IFrameEncoder
{
    /// <summary>Writes the video.</summary>
    /// <param name="frames">The time and the PNG file of each frame, in order.</param>
    /// <param name="end">The time at which the last frame ends.</param>
    /// <param name="temporary">The full path of the file to write.</param>
    /// <param name="token">Stops the encoding.</param>
    /// <returns>A task that ends when the file is complete.</returns>
    Task EncodeAsync(IReadOnlyList<(TimeSpan At,string Path)> frames,TimeSpan end,string temporary,CancellationToken token);
}

/// <summary>Decides whether a finished recording may be called complete. A file that fails here is never kept.</summary>
internal interface IVideoVerifier
{
    /// <summary>Checks a finished file and throws when it cannot be played.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="token">Stops the check.</param>
    /// <returns>A task that ends when the file was accepted.</returns>
    /// <exception cref="InfrastructureException">The recording is not valid.</exception>
    Task VerifyAsync(string path,CancellationToken token);
}

/// <summary>The MP4 and H.264 support of the host, checked before the first action.</summary>
internal static class VideoFormat
{
    /// <summary>Checks a profile that Windows returned.</summary>
    /// <param name="profile">The profile, or null.</param>
    /// <exception cref="InfrastructureException">The profile has no video.</exception>
    internal static void EnsureSupported(MediaEncodingProfile? profile)
    {
        if(profile?.Video==null) throw new InfrastructureException("EvidenceUnavailable: video format unsupported.");
    }

    /// <summary>Checks that this computer offers an MP4 video profile.</summary>
    /// <exception cref="InfrastructureException">The format is not supported.</exception>
    internal static void EnsureSupported()=>EnsureSupported(MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p));
}

/// <summary>Encodes the frames with the media components of Windows, in 720p.</summary>
internal sealed class FrameEncoder : IFrameEncoder
{
    /// <summary>The shortest time that one frame stays in the video.</summary>
    private static readonly TimeSpan _shortestClip=TimeSpan.FromMilliseconds(34);

    // A clip shorter than one frame at 30 fps would be dropped by the encoder.
    /// <summary>Returns how long a frame stays in the video.</summary>
    /// <param name="start">The time of the frame.</param>
    /// <param name="next">The time of the next frame, or the end of the recording.</param>
    /// <returns>The time between both, but never less than one frame at 30 fps.</returns>
    internal static TimeSpan ClipLength(TimeSpan start,TimeSpan next)=>TimeSpan.FromTicks(Math.Max((next-start).Ticks,_shortestClip.Ticks));

    /// <summary>Refuses a video that Windows could not encode.</summary>
    /// <param name="status">The result of the encoding.</param>
    /// <exception cref="InfrastructureException">The encoding failed.</exception>
    internal static void EnsureRendered(TranscodeFailureReason status)
    {
        if(status!=TranscodeFailureReason.None) throw new InfrastructureException("EvidenceUnavailable: video encoding failed.");
    }

    /// <inheritdoc/>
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
    /// <summary>Refuses a video without duration or without a frame that can be decoded.</summary>
    /// <param name="duration">The duration of the video.</param>
    /// <param name="thumbnailSize">The size in bytes of the decoded frame.</param>
    /// <exception cref="InfrastructureException">One of them is zero.</exception>
    internal static void EnsurePlayable(TimeSpan duration,ulong thumbnailSize)
    {
        if(duration<=TimeSpan.Zero || thumbnailSize==0) throw new InfrastructureException("EvidenceUnavailable: invalid recording.");
    }

    /// <inheritdoc/>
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
