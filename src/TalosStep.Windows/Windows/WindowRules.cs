using System.Diagnostics;

namespace TalosStep;

/// <summary>
/// The rules that decide which process, window and control may be acted on. They are plain functions of the facts they are given, so each rule
/// can be tested without a desktop. Facts are read lazily and in a fixed order, so a foreign process is rejected before anything else about it is read.
/// </summary>
internal static class WindowRules
{
    // Each fact is read lazily and in this order, so a foreign process is rejected before its start time or module is read.
    /// <summary>Tells whether a process is the one under test.</summary>
    /// <param name="exited">Tells whether it has exited.</param>
    /// <param name="session">Reads its Windows session.</param>
    /// <param name="started">Reads when it was created.</param>
    /// <param name="module">Reads the path of its file, or null when it is hidden.</param>
    /// <param name="currentSession">The Windows session of the test.</param>
    /// <param name="pinnedStart">The creation time that it must have, or null before a process was chosen.</param>
    /// <param name="requiredModule">The path that it must have, or null when any file is accepted.</param>
    /// <returns>True when every known fact matches.</returns>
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
    /// <summary>Reads the path of a module.</summary>
    /// <param name="module">The main module of a process, or null.</param>
    /// <returns>The path, or null.</returns>
    internal static string? FileNameOf(ProcessModule? module)=>module?.FileName;

    // The cheap window checks run first. The process lookup runs only for a visible, restored window.
    /// <summary>Tells whether a top-level window may be used.</summary>
    /// <param name="handle">The window handle.</param>
    /// <param name="visible">Tells whether it is visible.</param>
    /// <param name="iconic">Tells whether it is minimized.</param>
    /// <param name="allowed">Tells whether its process is the expected one.</param>
    /// <param name="dialog">True when a dialog is wanted.</param>
    /// <param name="owner">Reads the window that owns it.</param>
    /// <param name="expectedOwner">The main window, which must own a dialog.</param>
    /// <returns>True when the window qualifies.</returns>
    internal static bool Qualifies(nint handle,Func<bool> visible,Func<bool> iconic,Func<bool> allowed,
        bool dialog,Func<nint> owner,nint expectedOwner) =>
        handle!=0 && visible() && !iconic() && allowed() && (!dialog || owner()==expectedOwner);

    /// <summary>A window with a title bar.</summary>
    private const int Caption=0xC00000;
    /// <summary>A window that is not in the task bar.</summary>
    private const int ToolWindow=0x80;
    /// <summary>A window that lets the mouse through, such as the shadow of a menu.</summary>
    private const int Transparent=0x20;

    /// <summary>Tells whether a top-level window is an open menu or another list that belongs to a window.</summary>
    /// <param name="style">The style of the window.</param>
    /// <param name="extended">Its extended style.</param>
    /// <param name="owner">The window that owns it, or zero.</param>
    /// <returns>True when it has an owner and no title bar.</returns>
    internal static bool IsMenu(int style,int extended,nint owner) =>
        owner!=0 && (style & Caption)!=Caption && (extended & ToolWindow)!=0 && (extended & Transparent)==0;

    /// <summary>Tells whether a control may be used.</summary>
    /// <param name="owner">The process of the control.</param>
    /// <param name="expectedOwner">The process under test.</param>
    /// <param name="offscreen">Tells whether the control is off the screen.</param>
    /// <returns>True when the process matches and the control is on the screen.</returns>
    internal static bool IsUsable(int owner,int? expectedOwner,Func<bool> offscreen) => owner==expectedOwner && !offscreen();

    /// <summary>Tells whether a window still belongs to the process under test.</summary>
    /// <param name="thread">The thread of the window. Zero means that it no longer exists.</param>
    /// <param name="actual">The process that owns the window now.</param>
    /// <param name="pinned">The process under test.</param>
    /// <param name="allowed">Tells whether that process is still the same one.</param>
    /// <returns>True when nothing changed.</returns>
    internal static bool IsSameOwner(uint thread,int actual,int? pinned,Func<int,bool> allowed) =>
        thread!=0 && actual==pinned && allowed(actual);
}
