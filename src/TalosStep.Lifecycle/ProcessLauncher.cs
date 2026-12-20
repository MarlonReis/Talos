using System.Diagnostics;

namespace TalosStep.Lifecycle;

/// <summary>
/// Starts a process and takes ownership of it. It never uses a shell, runs each file in its own folder, passes arguments one by one
/// and tags the child with the attempt token so every process of an attempt can be correlated.
/// </summary>
internal sealed class ProcessLauncher(ProcessCommand? interpreter, int sessionId)
{
    /// <summary>Starts a setup command, a cleanup command or a dependency. It gets no window, and its output is read and thrown away.</summary>
    public OwnedProcess StartHelper(ProcessCommand command, string attemptId)
    {
        var owned = Start(command, attemptId, isHelper: true, capturesOutput: true);
        // A helper has no reader of its own, so its output is drained here and a full pipe can never block it.
        _ = DrainAsync(owned.Process.StandardOutput.BaseStream);
        _ = DrainAsync(owned.Process.StandardError.BaseStream);
        return owned;
    }

    /// <summary>Starts the application under test. Its output is redirected only when <paramref name="capture"/> is going to read it.</summary>
    public OwnedProcess StartApplication(ProcessCommand command, string attemptId, ConsoleCapture? capture) =>
        Start(command, attemptId, isHelper: false, capturesOutput: capture != null);

    private OwnedProcess Start(ProcessCommand command, string attemptId, bool isHelper, bool capturesOutput)
    {
        var info = new ProcessStartInfo
        {
            FileName = command.IsScript ? interpreter!.FilePath : command.FilePath,
            WorkingDirectory = Path.GetDirectoryName(command.FilePath)!,
            UseShellExecute = false,
            CreateNoWindow = isHelper,
            RedirectStandardOutput = capturesOutput,
            RedirectStandardError = capturesOutput
        };
        info.Environment["TALOSSTEP_ATTEMPT_ID"] = attemptId;
        if (command.IsScript)
        {
            info.ArgumentList.Add("--noprofile");
            info.ArgumentList.Add("--norc");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add("./" + Path.GetFileName(command.FilePath));
        }
        foreach (string argument in command.Args) info.ArgumentList.Add(argument);
        // Without shell execution, Start returns a new process or throws. It never returns null.
        var process = Process.Start(info)!;
        return new OwnedProcess(process, ProcessIdentity.Capture(process, sessionId));
    }

    internal static async Task DrainAsync(Stream stream)
    {
        try { await stream.CopyToAsync(Stream.Null).ConfigureAwait(false); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }
}
