namespace TalosStep;

/// <summary>What was kept and why. The manifest states it for the video, so a reader can tell a discarded recording from a missing one.</summary>
internal enum VideoState
{
    /// <summary>Recording was not requested.</summary>
    Disabled,
    /// <summary>The recording was verified and kept.</summary>
    Retained,
    /// <summary>The recording was verified and thrown away because the attempt passed and only failures keep a video.</summary>
    Discarded,
    /// <summary>A recording was requested but no valid file exists. Nothing is claimed to be complete.</summary>
    Unavailable
}

/// <summary>The evidence that stays after an attempt.</summary>
/// <param name="FailureScreenshot">True to keep <c>failure.png</c>.</param>
/// <param name="Video">True to keep <c>recording.mp4</c>.</param>
internal readonly record struct Retained(bool FailureScreenshot,bool Video);

/// <summary>
/// The retention decision, made once after every later command and cleanup step has run. It only looks at the outcome and at what exists. A video
/// is never created after the fact: it is recorded from the start and kept or dropped here.
/// </summary>
internal static class RetentionPolicy
{
    /// <summary>Decides what stays.</summary>
    /// <param name="screenshotOnFailure">True when the suite asked for a picture of a failure.</param>
    /// <param name="video">The recording policy of the suite.</param>
    /// <param name="failed">True when the attempt did not pass.</param>
    /// <param name="screenshotCaptured">True when a last picture exists.</param>
    /// <param name="videoVerified">True when the recording was reopened and checked.</param>
    /// <returns>What to keep.</returns>
    /// <remarks>
    /// <para>When a verified recording stays:</para>
    /// <code language="text">
    ///              passed    failed
    /// Off          -         -
    /// OnFailure    dropped   kept
    /// Always       kept      kept
    /// </code>
    /// </remarks>
    internal static Retained Decide(bool screenshotOnFailure,Recording video,bool failed,bool screenshotCaptured,bool videoVerified)=>
        new(screenshotOnFailure && failed && screenshotCaptured,videoVerified && (video==Recording.Always || failed));

    /// <summary>A video can only be called retained when it was verified and kept, and only unverified output is called unavailable.</summary>
    /// <param name="video">The recording policy of the suite.</param>
    /// <param name="verified">True when the recording was reopened and checked.</param>
    /// <param name="kept">True when the recording stays.</param>
    /// <returns>The state to write in the manifest.</returns>
    internal static VideoState StateOf(Recording video,bool verified,bool kept)=>
        video==Recording.Off ? VideoState.Disabled : !verified ? VideoState.Unavailable : kept ? VideoState.Retained : VideoState.Discarded;
}
