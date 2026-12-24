using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TalosStep.Core;

namespace TalosStep;

/// <summary>What a setting holds. A tool chooses its input control from it.</summary>
internal enum SettingKind
{
    /// <summary>The absolute path of an existing <c>.exe</c> file.</summary>
    Executable,
    /// <summary>Free text.</summary>
    Text,
    /// <summary>A whole number of milliseconds.</summary>
    Milliseconds,
    /// <summary>A whole number.</summary>
    Count,
    /// <summary>True or false.</summary>
    Flag,
    /// <summary>One of the names of <see cref="Recording"/>.</summary>
    Choice,
    /// <summary>An absolute folder.</summary>
    Folder,
}

/// <summary>One setting: its names, its range and its rule. <see cref="Settings.Validate"/> uses the same rule.</summary>
/// <param name="Name">The JSON name.</param>
/// <param name="Kind">What it holds.</param>
/// <param name="Value">Reads it.</param>
/// <param name="Accepts">Tells whether the value can be used.</param>
/// <param name="Minimum">The smallest number. It has no meaning for the other kinds.</param>
/// <param name="Maximum">The largest number. It has no meaning for the other kinds.</param>
internal sealed record SettingField(string Name,SettingKind Kind,Func<Settings,object?> Value,Func<Settings,bool> Accepts,int Minimum=0,int Maximum=0)
{
    /// <summary>The environment variable: <c>stepTimeoutMs</c> becomes <c>TALOSSTEP_STEP_TIMEOUT_MS</c>.</summary>
    public string Variable {get;}="TALOSSTEP_"+string.Concat(Name.Select(letter=>char.IsUpper(letter) ? "_"+letter : char.ToUpperInvariant(letter).ToString()));
}

/// <summary>Every setting of <see cref="Settings"/>, in the order they are documented. It is the only place that knows the ranges.</summary>
internal static class SettingFields
{
    /// <summary>The application to test.</summary>
    internal static SettingField Application {get;}=new("application",SettingKind.Executable,s=>s.Application,s=>!string.IsNullOrWhiteSpace(s.Application) &&
        Path.IsPathFullyQualified(s.Application) && s.Application.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) && File.Exists(s.Application));

    /// <summary>The title of the main window.</summary>
    internal static SettingField MainWindow {get;}=new("mainWindow",SettingKind.Text,s=>s.MainWindow,s=>!string.IsNullOrWhiteSpace(s.MainWindow));

    /// <summary>The control that shows that the application is ready.</summary>
    internal static SettingField ReadyControl {get;}=new("readyControl",SettingKind.Text,s=>s.ReadyControl,_=>true);

    /// <summary>The time to find the main window.</summary>
    internal static SettingField OpenTimeoutMs {get;}=Limit("openTimeoutMs",s=>s.OpenTimeoutMs);

    /// <summary>The time of one step.</summary>
    internal static SettingField StepTimeoutMs {get;}=Limit("stepTimeoutMs",s=>s.StepTimeoutMs);

    /// <summary>The time of the whole attempt.</summary>
    internal static SettingField AttemptTimeoutMs {get;}=Limit("attemptTimeoutMs",s=>s.AttemptTimeoutMs);

    /// <summary>The pause between two queries.</summary>
    internal static SettingField PollMs {get;}=Number("pollMs",SettingKind.Milliseconds,s=>s.PollMs,(int)RunLimits.LongestPoll.TotalMilliseconds);

    /// <summary>Whether a failed attempt keeps a picture.</summary>
    internal static SettingField ScreenshotOnFailure {get;}=new("screenshotOnFailure",SettingKind.Flag,s=>s.ScreenshotOnFailure,_=>true);

    /// <summary>When a video is kept.</summary>
    internal static SettingField Video {get;}=new("video",SettingKind.Choice,s=>s.Video,s=>Enum.IsDefined(s.Video));

    /// <summary>Whether missing evidence fails an attempt.</summary>
    internal static SettingField EvidenceRequired {get;}=new("evidenceRequired",SettingKind.Flag,s=>s.EvidenceRequired,_=>true);

    /// <summary>The root folder of the evidence.</summary>
    internal static SettingField EvidenceDirectory {get;}=new("evidenceDirectory",SettingKind.Folder,s=>s.EvidenceDirectory,s=>Path.IsPathFullyQualified(s.EvidenceDirectory));

    /// <summary>The frames in each second of a video.</summary>
    internal static SettingField FramesPerSecond {get;}=Number("framesPerSecond",SettingKind.Count,s=>s.FramesPerSecond,30);

    /// <summary>The frames that can wait to be written.</summary>
    internal static SettingField QueueCapacity {get;}=Number("queueCapacity",SettingKind.Count,s=>s.QueueCapacity,64);

    /// <summary>The time to finish the evidence.</summary>
    internal static SettingField FinalizationTimeoutMs {get;}=Limit("finalizationTimeoutMs",s=>s.FinalizationTimeoutMs);

    /// <summary>All the settings.</summary>
    internal static IReadOnlyList<SettingField> All {get;}=
    [
        Application,MainWindow,ReadyControl,OpenTimeoutMs,StepTimeoutMs,AttemptTimeoutMs,PollMs,ScreenshotOnFailure,Video,EvidenceRequired,
        EvidenceDirectory,FramesPerSecond,QueueCapacity,FinalizationTimeoutMs
    ];

    /// <summary>A time limit.</summary>
    /// <param name="name">The JSON name.</param>
    /// <param name="value">Reads the milliseconds.</param>
    /// <returns>The setting.</returns>
    private static SettingField Limit(string name,Func<Settings,int> value)=>
        Number(name,SettingKind.Milliseconds,value,(int)RunLimits.LongestLimit.TotalMilliseconds);

    /// <summary>A number from 1 to a maximum.</summary>
    /// <param name="name">The JSON name.</param>
    /// <param name="kind">What the number counts.</param>
    /// <param name="value">Reads the number.</param>
    /// <param name="maximum">The largest value.</param>
    /// <returns>The setting.</returns>
    private static SettingField Number(string name,SettingKind kind,Func<Settings,int> value,int maximum)=>
        new(name,kind,s=>value(s),s=>value(s)>=1 && value(s)<=maximum,1,maximum);
}
