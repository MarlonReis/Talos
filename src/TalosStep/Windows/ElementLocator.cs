using System.Collections.Immutable;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>How a control is named: by its accessible name, or by its automation id when the selector starts with #.</summary>
internal enum LocatorKind { Name, AutomationId }

/// <summary>
/// A request to find one control. It never changes after it was built, so the same locator can be resolved again at every query and a control that
/// was recreated in the meantime is found anew. It holds the accessible name or the automation id, the control types that are acceptable and the scopes
/// (panels and dialogs) that must contain the control. Text is compared exactly, so an accent or a letter case that differs is a different name.
/// </summary>
internal sealed record Locator(LocatorKind Kind, string Value, ImmutableArray<ControlType> Types, ImmutableArray<Scope> Ancestors)
{
    public static Locator For(string selector, ImmutableArray<ControlType> types = default, ImmutableArray<Scope> ancestors = default) =>
        new(selector.StartsWith('#') ? LocatorKind.AutomationId : LocatorKind.Name,
            selector.StartsWith('#') ? selector[1..] : selector,
            types.IsDefault ? [] : types, ancestors.IsDefault ? [] : ancestors);

    /// <summary>The locator for the target of a command, with the scopes of the command as its ancestors.</summary>
    public static Locator From(Command command) => For(command.Selector, ancestors: [.. command.Scopes]);

    /// <summary>
    /// Whether a control with this name and automation id is the one asked for. Windows may treat two spellings of the same text, for example a letter
    /// with an accent written as one character or as two, as equal. The framework does not. Text is compared character by character and letter case counts.
    /// </summary>
    public bool Accepts(string actualName, string actualId) =>
        string.Equals(Kind == LocatorKind.AutomationId ? actualId : actualName, Value, StringComparison.Ordinal);

    public Condition ToCondition()
    {
        Condition match = Kind == LocatorKind.AutomationId
            ? new PropertyCondition(UI.AutomationIdProperty, Value)
            : new PropertyCondition(UI.NameProperty, Value);
        if (Types.IsEmpty) return match;
        Condition type = Types.Length == 1
            ? new PropertyCondition(UI.ControlTypeProperty, Types[0])
            : new OrCondition([.. Types.Select(t => (Condition)new PropertyCondition(UI.ControlTypeProperty, t))]);
        return new AndCondition(match, type);
    }
}

/// <summary>Where a locator led: the control (or nothing yet), the window that input would go to, and whether a scope on the way is missing.</summary>
internal readonly record struct Resolution(UI? Control, nint CaptureWindow, bool ScopeMissing);

/// <summary>
/// Finds controls and only finds them. It walks the scopes of a locator, keeps the search inside the process that was pinned, and ignores
/// controls that are off screen. Zero matches are not an error, because the control may simply not exist yet. More than one match is an error,
/// because choosing one silently could act on the wrong control. It never sends input.
/// </summary>
internal sealed class ElementLocator(Func<int?> pinnedProcess, Func<int, bool> allowed)
{
    // A control and the text label it exposes as a child are one logical target. Keep the outermost match.
    internal static UI? One(IEnumerable<UI> results)
    {
        var found = results.ToList();
        var matches = found.Where(item => !found.Any(other => !ReferenceEquals(other, item) && IsInside(item, other))).ToList();
        if (matches.Count == 0) return null;
        if (matches.Count > 1)
        {
            // The message is fixed text. It never names the control, its value or the window, so it is safe to log.
            var ambiguity = new InvalidOperationException("AmbiguousElement: provide a unique ID or scope.");
            ambiguity.Data["Code"] = "AmbiguousElement";
            ambiguity.Data["Matches"] = matches.Count;
            throw ambiguity;
        }
        return matches[0];
    }

    private static bool IsInside(UI element, UI ancestor)
    {
        var walker = TreeWalker.ControlViewWalker;
        for (var parent = walker.GetParent(element); parent != null; parent = walker.GetParent(parent))
            if (Automation.Compare(parent, ancestor)) return true;
        return false;
    }

    /// <summary>A top-level window of the pinned process, or a dialog owned by the main window.</summary>
    public UI? Top(Locator locator, bool dialog, nint mainWindow)
    {
        var match = locator.ToCondition();
        var pid = pinnedProcess();
        var filter = pid.HasValue ? new AndCondition(match, new PropertyCondition(UI.ProcessIdProperty, pid.Value)) : match;
        IEnumerable<UI> candidates = dialog
            ? OwnedWindows(mainWindow, locator)
            : UI.RootElement.FindAll(TreeScope.Children, filter).Cast<UI>();
        return One(candidates.Where(e => locator.Accepts(e.Current.Name, e.Current.AutomationId)).Where(e =>
        {
            var handle = (nint)e.Current.NativeWindowHandle;
            return WindowRules.Qualifies(handle, () => Desktop.IsWindowVisible(handle), () => Desktop.IsIconic(handle),
                () => allowed(e.Current.ProcessId), dialog, () => Desktop.GetWindow(handle, 4), mainWindow);
        }));
    }

    private IEnumerable<UI> OwnedWindows(nint owner, Locator locator)
    {
        for (nint handle = Desktop.GetWindow(owner, 0); handle != 0; handle = Desktop.GetWindow(handle, 2))
        {
            if (handle == owner || Desktop.GetWindow(handle, 4) != owner ||
                !Desktop.IsWindowVisible(handle) || Desktop.IsIconic(handle)) continue;
            uint thread = Desktop.GetWindowThreadProcessId(handle, out int processId);
            if (!WindowRules.IsSameOwner(thread, processId, pinnedProcess(), allowed)) continue;
            var window = UI.FromHandle(handle);
            if (locator.Accepts(window.Current.Name, window.Current.AutomationId)) yield return window;
        }
    }

    /// <summary>A control below <paramref name="root"/> that belongs to the pinned process and is on screen.</summary>
    public UI? Find(UI root, Locator locator) => One(root.FindAll(TreeScope.Descendants, locator.ToCondition())
        .Cast<UI>().Where(e => locator.Accepts(e.Current.Name, e.Current.AutomationId)).Where(e => WindowRules.IsUsable(e.Current.ProcessId, pinnedProcess(), () => e.Current.IsOffscreen)));

    /// <summary>Walks the scopes of the locator from the main window and then looks for the control. The result is looked up anew every time.</summary>
    public Resolution Resolve(Locator target, nint mainWindow)
    {
        UI current = UI.FromHandle(mainWindow);
        nint capture = mainWindow;
        foreach (var scope in target.Ancestors)
        {
            var step = Locator.For(scope.Selector);
            var next = scope.Dialog ? Top(step, true, mainWindow) : Find(current, step);
            if (next == null) return new Resolution(null, capture, true);
            current = next;
            if (scope.Dialog) capture = current.Current.NativeWindowHandle;
        }
        return new Resolution(Find(current, target), capture, false);
    }
}
