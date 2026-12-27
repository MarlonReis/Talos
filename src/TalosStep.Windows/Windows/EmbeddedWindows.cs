using System.Runtime.InteropServices;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>
/// The parts of a window that belong to another process, for example a web browser inside a desktop application. Their controls are never used and
/// their pixels are never kept. Reading them can also take many seconds, so a search walks around them.
/// </summary>
internal static class EmbeddedWindows
{
    /// <summary>The relation of a window to the one that directly contains it.</summary>
    private const uint DirectParent=1;

    /// <summary>The relation of a window to the one that owns it.</summary>
    private const uint Owner=4;
    /// <summary>The position of the style of a window.</summary>
    private const int Style=-16;
    /// <summary>The position of the extended style of a window.</summary>
    private const int ExtendedStyle=-20;

    /// <summary>Receives one window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="argument">Not used.</param>
    /// <returns>True to go on.</returns>
    private delegate bool Visitor(nint window,nint argument);

    /// <summary>Visits every window inside another one, at any depth.</summary>
    /// <param name="parent">The outer window.</param>
    /// <param name="visitor">Receives each window.</param>
    /// <param name="argument">Not used.</param>
    /// <returns>Not used by Windows.</returns>
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent,Visitor visitor,nint argument);
    /// <summary>Visits every top-level window.</summary>
    /// <param name="visitor">Receives each window.</param>
    /// <param name="argument">Not used.</param>
    /// <returns>Not used, because the visitor never stops.</returns>
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor,nint argument);
    /// <summary>Reads a number that belongs to a window.</summary>
    /// <param name="window">The window handle.</param>
    /// <param name="index">The position of the number.</param>
    /// <returns>The number, or zero.</returns>
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(nint window,int index);
    /// <summary>Reads the window that contains another one.</summary>
    /// <param name="window">The window handle.</param>
    /// <param name="relation">The relation.</param>
    /// <returns>The other window, or zero.</returns>
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window,uint relation);

    /// <summary>Finds the visible windows of other processes inside a window. A window inside one of them is not listed again.</summary>
    /// <param name="window">The window to look in.</param>
    /// <param name="pid">The process that owns the window.</param>
    /// <returns>The window handles, in the order of Windows.</returns>
    internal static List<nint> In(nint window,int pid)
    {
        var found=new List<nint>();
        EnumChildWindows(window,(child,_)=>
        {
            if(OwnerOf(child)!=pid && OwnerOf(GetAncestor(child,DirectParent))==pid && Desktop.IsWindowVisible(child)) found.Add(child);
            return true;
        },0);
        return found;
    }

    /// <summary>Finds the visible windows of a process inside its own window.</summary>
    /// <param name="window">The window to look in.</param>
    /// <param name="pid">The process.</param>
    /// <returns>The window handles, in the order of Windows.</returns>
    internal static List<nint> Own(nint window,int pid)
    {
        var found=new List<nint>();
        EnumChildWindows(window,(child,_)=>
        {
            if(OwnerOf(child)==pid && Desktop.IsWindowVisible(child)) found.Add(child);
            return true;
        },0);
        return found;
    }

    /// <summary>Finds the open menus of a process.</summary>
    /// <param name="pid">The process.</param>
    /// <returns>The window handles.</returns>
    internal static List<nint> Menus(int pid)
    {
        var found=new List<nint>();
        EnumWindows((window,_)=>
        {
            if(OwnerOf(window)==pid && Desktop.IsWindowVisible(window) &&
                WindowRules.IsMenu(GetWindowLong(window,Style),GetWindowLong(window,ExtendedStyle),Desktop.GetWindow(window,Owner))) found.Add(window);
            return true;
        },0);
        return found;
    }

    /// <summary>Tells whether a window is directly inside another one.</summary>
    /// <param name="window">The inner window, or zero.</param>
    /// <param name="parent">The outer window.</param>
    /// <returns>True when it is.</returns>
    internal static bool IsDirectChild(nint window,nint parent)=>GetAncestor(window,DirectParent)==parent;

    /// <summary>Finds the window that draws a control. Many controls have no window of their own.</summary>
    /// <param name="control">The control.</param>
    /// <returns>The window handle.</returns>
    internal static nint HandleOf(UI control)
    {
        int handle;
        while((handle=control.Current.NativeWindowHandle)==0) control=TreeWalker.ControlViewWalker.GetParent(control);
        return handle;
    }

    /// <summary>Reads the process of a window.</summary>
    /// <param name="window">The window handle.</param>
    /// <returns>The process ID. Zero when the window does not exist any more.</returns>
    private static int OwnerOf(nint window)
    {
        Desktop.GetWindowThreadProcessId(window,out int owner);
        return owner;
    }

    /// <summary>Finds the controls below a control, without the ones inside the windows of other processes.</summary>
    /// <param name="root">The control to search. It is not part of the result.</param>
    /// <param name="condition">The controls to find.</param>
    /// <param name="embedded">The windows of other processes, from <see cref="In"/>.</param>
    /// <returns>The controls.</returns>
    internal static IEnumerable<UI> FindAround(UI root,Condition condition,IReadOnlyCollection<nint> embedded)
    {
        if(embedded.Count==0) return root.FindAll(TreeScope.Descendants,condition).Cast<UI>();
        var closed=new HashSet<string>();
        var open=new HashSet<string>();
        foreach(nint window in embedded)
        {
            var control=UI.FromHandle(window);
            closed.Add(KeyOf(control));
            for(var parent=TreeWalker.ControlViewWalker.GetParent(control);parent!=null;parent=TreeWalker.ControlViewWalker.GetParent(parent))
                open.Add(KeyOf(parent));
        }
        var found=new List<UI>();
        Walk(root);
        return found;

        // Only a control that contains such a window is opened level by level. Every other one is searched at once.
        void Walk(UI parent)
        {
            foreach(UI child in parent.FindAll(TreeScope.Children,Condition.TrueCondition))
            {
                string key=KeyOf(child);
                if(closed.Contains(key)) continue;
                bool isOpen=open.Contains(key);
                found.AddRange(child.FindAll(isOpen ? TreeScope.Element : TreeScope.Subtree,condition).Cast<UI>());
                if(isOpen) Walk(child);
            }
        }
    }

    /// <summary>The identity that UI Automation gives to a control while it exists.</summary>
    /// <param name="control">The control.</param>
    /// <returns>The identity as text.</returns>
    private static string KeyOf(UI control)=>string.Join('.',control.GetRuntimeId());
}
