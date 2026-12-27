// Measures where the search for a control spends its time. It sends no input. It writes counts, times, window classes, control types and
// automation IDs, and never a name, a title or a value.
//   SearchTime measure <process name> <automation id of the window> <automation id to find>
//   SearchTime windows <process name>
//   SearchTime app <seconds>      opens a window with many controls, to try the tool
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

internal static class Program
{
    private static readonly Stopwatch Limit = Stopwatch.StartNew();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["app", var seconds]) { App(int.Parse(seconds)); return 0; }
        // Automation calls run without a message loop of their own, as in the framework.
        int code = 1;
        var worker = new Thread(() => code = Run(args));
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
        worker.Join();
        return code;
    }

    private static int Run(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("measure <process> <window id> <control id> | windows <process> | app <seconds>"); return 1; }
        var pids = Process.GetProcessesByName(args[1]).Select(p => p.Id).ToHashSet();
        if (pids.Count == 0) { Console.WriteLine("The process is not running."); return 1; }
        if (args[0] == "windows") { Windows(pids); return 0; }
        UI? window = UI.RootElement.FindAll(TreeScope.Children, new PropertyCondition(UI.AutomationIdProperty, args[2])).Cast<UI>()
            .FirstOrDefault(w => pids.Contains(w.Current.ProcessId));
        if (window == null) { Console.WriteLine("The window was not found."); return 1; }
        nint handle = window.Current.NativeWindowHandle;
        var id = new PropertyCondition(UI.AutomationIdProperty, args[3]);

        Native.GetWindowThreadProcessId(handle, out int pid);
        var children = new List<nint>();
        Native.EnumChildWindows(handle, (w, _) => { children.Add(w); return true; }, 0);
        Console.WriteLine($"windows inside: {children.Count}, visible: {children.Count(Native.IsWindowVisible)}, of other processes: {children.Count(w => Owner(w) != pid)}");
        for (int i = 0; i < 3; i++) Time("answer of the window to an empty message", () => Native.SendMessageTimeout(handle, 0, 0, 0, 0, 60000, out _) == 0 ? -1 : 1);

        // The same search again shows whether the first one only waited for the application to start.
        for (int i = 0; i < 1; i++) Time("managed: all descendants with the ID", () => window.FindAll(TreeScope.Descendants, id).Count);

        var native = (INativeAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("e22ad333-b25f-460c-83d0-0581107395c9"))!)!;
        native.ElementFromHandle(handle, out var root);
        native.CreatePropertyCondition(30011, args[3], out var condition);
        native.CreateTrueCondition(out var all);
        for (int i = 0; i < 1; i++) Time("native: all descendants with the ID", () => { root.FindAll(4, condition, out var found); return Length(found); });
        Time("native: first descendant with the ID", () => { root.FindFirst(4, condition, out var found); return found == null ? 0 : 1; });
        Time("native: all descendants", () => { root.FindAll(4, all, out var found); return Length(found); });

        var visible = children.Where(Native.IsWindowVisible).ToList();
        foreach (var group in children.GroupBy(ClassOf).OrderByDescending(g => g.Count()).Take(12)) Console.WriteLine($"  {group.Count()} windows of class {group.Key}, visible: {group.Count(Native.IsWindowVisible)}");
        var sample = visible.Take(200).ToList();
        Time($"IDs of {sample.Count} visible windows, one by one", () => sample.Count(w => IdOf(w) == args[3]));
        Time($"IDs of {sample.Count} visible windows, 8 at a time", () => sample.AsParallel().WithDegreeOfParallelism(8).Count(w => IdOf(w) == args[3]));
        Time($"IDs of all {visible.Count} visible windows, 8 at a time", () => visible.AsParallel().WithDegreeOfParallelism(8).Count(w => IdOf(w) == args[3]));
        // Each window without the windows inside it: the parts that a search could read at the same time.
        Time("managed: subtrees of the children, 8 at a time", () => window.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<UI>().ToList()
            .AsParallel().WithDegreeOfParallelism(8).Sum(part => part.FindAll(TreeScope.Subtree, id).Count));
        Limit.Restart();
        Console.WriteLine("where the managed search spends its time (parts over 300 ms):");
        Drill(window, id, 0);
        return 0;
    }

    private static void Drill(UI parent, Condition id, int depth)
    {
        var watch = Stopwatch.StartNew();
        var parts = parent.FindAll(TreeScope.Children, Condition.TrueCondition);
        Console.WriteLine($"{new string(' ', depth * 2)}list of {parts.Count} children: {watch.ElapsedMilliseconds} ms");
        foreach (UI part in parts)
        {
            if (Limit.Elapsed > TimeSpan.FromSeconds(90)) { Console.WriteLine("stopped after 90 seconds"); return; }
            watch.Restart();
            int count;
            string what;
            try
            {
                count = part.FindAll(TreeScope.Subtree, id).Count;
                long spent = watch.ElapsedMilliseconds;
                if (spent < 300 && count == 0) continue;
                what = Describe(part);
                Console.WriteLine($"{new string(' ', depth * 2)}- {spent} ms, found {count}: {what}");
                if (spent >= 300 && depth < 12) Drill(part, id, depth + 1);
            }
            catch (Exception e) { Console.WriteLine($"{new string(' ', depth * 2)}- {watch.ElapsedMilliseconds} ms, {e.GetType().Name}"); }
        }
    }

    private static string ClassOf(nint window) { var name = new StringBuilder(256); Native.GetClassName(window, name, name.Capacity); return name.ToString(); }
    private static string IdOf(nint window) { try { return UI.FromHandle(window).Current.AutomationId; } catch (Exception) { return ""; } }

    private static string Describe(UI part)
    {
        var now = part.Current;
        return $"{now.ControlType.ProgrammaticName} class={now.ClassName} id={now.AutomationId} framework={now.FrameworkId} window={now.NativeWindowHandle != 0} offscreen={now.IsOffscreen} process={now.ProcessId}";
    }

    // The windows of the process, for example an open menu.
    private static void Windows(HashSet<int> pids)
    {
        Native.EnumWindows((w, _) =>
        {
            if (!pids.Contains(Owner(w)) || !Native.IsWindowVisible(w)) return true;
            var name = new StringBuilder(256);
            Native.GetClassName(w, name, name.Capacity);
            nint owner = Native.GetWindow(w, 4);
            Console.WriteLine($"window {w:X} class={name} owner={owner:X} hasTitle={Native.GetWindowTextLength(w) > 0} style={Native.GetWindowLong(w, -16):X8} extended={Native.GetWindowLong(w, -20):X8}");
            try
            {
                var control = UI.FromHandle(w);
                Console.WriteLine("  " + Describe(control));
                Tree(control, 1);
            }
            catch (Exception e) { Console.WriteLine("  " + e.GetType().Name); }
            return true;
        }, 0);
    }

    private static void Tree(UI parent, int depth)
    {
        if (depth > 3) return;
        foreach (UI part in parent.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<UI>().Take(15))
        {
            Console.WriteLine(new string(' ', depth * 2 + 2) + Describe(part) + " patterns=" + string.Join(',', part.GetSupportedPatterns().Select(p => p.ProgrammaticName.Replace("PatternIdentifiers.Pattern", ""))));
            Tree(part, depth + 1);
        }
    }

    private static void Time(string what, Func<int> work)
    {
        var watch = Stopwatch.StartNew();
        string result;
        try { result = work().ToString(); } catch (Exception e) { result = e.GetType().Name; }
        Console.WriteLine($"{watch.ElapsedMilliseconds,7} ms  {what}: {result}");
    }

    private static int Length(INativeArray? found) { if (found == null) return 0; found.Length(out int n); return n; }
    private static int Owner(nint window) { Native.GetWindowThreadProcessId(window, out int owner); return owner; }

    private static void App(int seconds)
    {
        var form = new System.Windows.Forms.Form { Name = "Big", Width = 900, Height = 700 };
        for (int p = 0; p < 20; p++)
        {
            var panel = new System.Windows.Forms.Panel { Name = "panel" + p, Left = p * 20, Width = 100, Height = 500 };
            for (int c = 0; c < 20; c++) panel.Controls.Add(new System.Windows.Forms.Button { Name = $"button{p}x{c}", Top = c * 10, Height = 10 });
            form.Controls.Add(panel);
        }
        var end = new System.Windows.Forms.Timer { Interval = seconds * 1000, Enabled = true };
        end.Tick += (_, _) => form.Close();
        System.Windows.Forms.Application.Run(form);
    }
}

internal delegate bool Visitor(nint window, nint argument);

internal static class Native
{
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(nint parent, Visitor visitor, nint argument);
    [DllImport("user32.dll")] public static extern bool EnumWindows(Visitor visitor, nint argument);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] public static extern nint SendMessageTimeout(nint window, uint message, nint first, nint second, uint flags, uint limit, out nint result);
}

// The start of the interfaces of UIAutomationCore.dll, in the order of UIAutomationClient.h.
[ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INativeAutomation
{
    void S0(); void S1(); void S2();
    void ElementFromHandle(nint window, out INativeElement element);
    void S4(); void S5(); void S6(); void S7(); void S8(); void S9(); void S10(); void S11(); void S12(); void S13(); void S14(); void S15(); void S16(); void S17();
    void CreateTrueCondition(out INativeCondition condition);
    void S19();
    void CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value, out INativeCondition condition);
}

[ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INativeElement
{
    void SetFocus(); void GetRuntimeId();
    void FindFirst(int scope, [MarshalAs(UnmanagedType.Interface)] INativeCondition condition, out INativeElement? found);
    void FindAll(int scope, [MarshalAs(UnmanagedType.Interface)] INativeCondition condition, out INativeArray? found);
}

[ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INativeArray { void Length(out int length); }

[ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INativeCondition;
