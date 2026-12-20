using System.Diagnostics;

namespace TalosStep;

/// <summary>
/// The rules that decide which process, window and control may be acted on. They are plain functions of the facts they are given, so each rule
/// can be tested without a desktop. Facts are read lazily and in a fixed order, so a foreign process is rejected before anything else about it is read.
/// </summary>
internal static class WindowRules
{
    // Each fact is read lazily and in this order, so a foreign process is rejected before its start time or module is read.
    internal static bool IsExpectedProcess(Func<bool> exited,Func<int> session,Func<DateTime> started,Func<string?> module,
        int currentSession,DateTime? pinnedStart,string? requiredModule)
    {
        if(exited()) return false;
        if(session()!=currentSession) return false;
        if(pinnedStart.HasValue && started()!=pinnedStart.Value) return false;
        if(requiredModule==null) return true;
        return string.Equals(module(),requiredModule,StringComparison.OrdinalIgnoreCase);
    }

    // A process can hide its main module from a non-elevated reader. That is never a match for a required path.
    internal static string? FileNameOf(ProcessModule? module)=>module?.FileName;

    // The cheap window checks run first. The process lookup runs only for a visible, restored window.
    internal static bool Qualifies(nint handle,Func<bool> visible,Func<bool> iconic,Func<bool> allowed,
        bool dialog,Func<nint> owner,nint expectedOwner) =>
        handle!=0 && visible() && !iconic() && allowed() && (!dialog || owner()==expectedOwner);

    internal static bool IsUsable(int owner,int? expectedOwner,Func<bool> offscreen) => owner==expectedOwner && !offscreen();

    internal static bool IsSameOwner(uint thread,int actual,int? pinned,Func<int,bool> allowed) =>
        thread!=0 && actual==pinned && allowed(actual);
}
