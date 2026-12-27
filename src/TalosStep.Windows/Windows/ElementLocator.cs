using System.Collections.Immutable;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>How a control is named: by its accessible name, or by its automation id when the selector starts with #.</summary>
internal enum LocatorKind
{
    /// <summary>The exact accessible name.</summary>
    Name,
    /// <summary>The automation ID, written with <c>#</c> in a selector.</summary>
    AutomationId,
}

/// <summary>
/// A request to find one control. It never changes after it was built, so the same locator can be resolved again at every query and a control that
/// was recreated in the meantime is found anew. It holds the accessible name or the automation id, the control types that are acceptable and the scopes
/// (panels and dialogs) that must contain the control. Text is compared exactly, so an accent or a letter case that differs is a different name.
/// </summary>
/// <param name="Kind">Which property holds the text.</param>
/// <param name="Value">The exact text, without <c>#</c>.</param>
/// <param name="Types">The control types that are acceptable. Empty means any type.</param>
/// <param name="Ancestors">The panels and dialogs that must contain the control, from the outside in.</param>
internal sealed record Locator(LocatorKind Kind, string Value, ImmutableArray<ControlType> Types, ImmutableArray<Scope> Ancestors)
{
    /// <summary>Creates a locator from a selector.</summary>
    /// <param name="selector"><c>#automationId</c> or the exact accessible name.</param>
    /// <param name="types">The control types that are acceptable. Empty means any type.</param>
    /// <param name="ancestors">The panels and dialogs that must contain the control.</param>
    /// <returns>The locator.</returns>
    public static Locator For(string selector, ImmutableArray<ControlType> types = default, ImmutableArray<Scope> ancestors = default) =>
        new(selector.StartsWith('#') ? LocatorKind.AutomationId : LocatorKind.Name,
            selector.StartsWith('#') ? selector[1..] : selector,
            types.IsDefault ? [] : types, ancestors.IsDefault ? [] : ancestors);

    /// <summary>The locator for the target of a command, with the scopes of the command as its ancestors.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The locator.</returns>
    public static Locator From(Command command) => For(command.Selector, ancestors: [.. command.Scopes]);

    /// <summary>
    /// Whether a control with this name and automation id is the one asked for. Windows may treat two spellings of the same text, for example a letter
    /// with an accent written as one character or as two, as equal. The framework does not. Text is compared character by character and letter case counts.
    /// </summary>
    /// <param name="actualName">The accessible name of the control.</param>
    /// <param name="actualId">The automation ID of the control.</param>
    /// <returns>True when the text of this locator is exactly the same.</returns>
    public bool Accepts(string actualName, string actualId) =>
        string.Equals(Kind == LocatorKind.AutomationId ? actualId : actualName, Value, StringComparison.Ordinal);

    /// <summary>Creates the UI Automation search for this locator. <see cref="Accepts"/> must still compare the text of each result.</summary>
    /// <returns>The condition.</returns>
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
/// <param name="Control">The control, or null when it was not found.</param>
/// <param name="CaptureWindow">The window that input would go to.</param>
/// <param name="ScopeMissing">True when a panel or dialog on the way was not found.</param>
internal readonly record struct Resolution(UI? Control, nint CaptureWindow, bool ScopeMissing);

/// <summary>
/// Finds controls and only finds them. It walks the scopes of a locator, keeps the search inside the process that was pinned, and ignores
/// controls that are off screen. Zero matches are not an error, because the control may simply not exist yet. More than one match is an error,
/// because choosing one silently could act on the wrong control. It never sends input.
/// </summary>
/// <param name="pinnedProcess">Returns the process that the search is tied to, or null before a window was chosen.</param>
/// <param name="allowed">Tells whether a process may be used.</param>
internal sealed class ElementLocator(Func<int?> pinnedProcess, Func<int, bool> allowed)
{
    // A control and the text label it exposes as a child are one logical target. Keep the outermost match.
    /// <summary>Reduces the results to one control.</summary>
    /// <param name="results">The controls that match.</param>
    /// <returns>The control, or null when there is none.</returns>
    /// <exception cref="InvalidOperationException">More than one separate control matches.</exception>
    internal static UI? One(IEnumerable<UI> results)
    {
        var matches = Outermost(results);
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

    /// <summary>Drops every match that is inside another match.</summary>
    /// <param name="results">The controls that match.</param>
    /// <returns>The separate controls.</returns>
    internal static List<UI> Outermost(IEnumerable<UI> results)
    {
        var found = results.ToList();
        return found.Where(item => !found.Any(other => !ReferenceEquals(other, item) && IsInside(item, other))).ToList();
    }

    /// <summary>Tells whether a control is inside another one.</summary>
    /// <param name="element">The inner control.</param>
    /// <param name="ancestor">The outer control.</param>
    /// <returns>True when it is inside.</returns>
    private static bool IsInside(UI element, UI ancestor)
    {
        var walker = TreeWalker.ControlViewWalker;
        for (var parent = walker.GetParent(element); parent != null; parent = walker.GetParent(parent))
            if (Automation.Compare(parent, ancestor)) return true;
        return false;
    }

    /// <summary>A top-level window of the pinned process, or a dialog owned by the main window.</summary>
    /// <param name="locator">The title or automation ID of the window.</param>
    /// <param name="dialog">True to look for a dialog of the main window.</param>
    /// <param name="mainWindow">The handle of the main window.</param>
    /// <returns>The window, or null when there is none yet.</returns>
    public UI? Top(Locator locator, bool dialog, nint mainWindow)
    {
        var match = locator.ToCondition();
        var pid = pinnedProcess();
        var filter = pid.HasValue ? new AndCondition(match, new PropertyCondition(UI.ProcessIdProperty, pid.Value)) : match;
        IEnumerable<UI> candidates = UI.RootElement.FindAll(TreeScope.Children, filter).Cast<UI>();
        // UI Automation parents an owned window under its owner, not under the desktop.
        if (dialog) candidates = candidates.Concat(UI.FromHandle(mainWindow).FindAll(TreeScope.Children, filter).Cast<UI>())
            .GroupBy(e => e.Current.NativeWindowHandle).Select(g => g.First());
        return One(candidates.Where(e => locator.Accepts(e.Current.Name, e.Current.AutomationId)).Where(e =>
        {
            var handle = (nint)e.Current.NativeWindowHandle;
            return WindowRules.Qualifies(handle, () => Desktop.IsWindowVisible(handle), () => Desktop.IsIconic(handle),
                () => allowed(e.Current.ProcessId), dialog, () => Desktop.GetWindow(handle, 4), mainWindow);
        }));
    }

    /// <summary>A control below <paramref name="root"/> that belongs to the pinned process and is on screen.</summary>
    /// <param name="root">The window or panel to search.</param>
    /// <param name="locator">The control to find.</param>
    /// <returns>The control, or null when there is none yet.</returns>
    public UI? Find(UI root, Locator locator) => One(Matches(root, locator));

    /// <summary>Every control below <paramref name="root"/> that <see cref="Find"/> considers.</summary>
    /// <param name="root">The window or panel to search.</param>
    /// <param name="locator">The controls to find.</param>
    /// <returns>The controls, with the nested ones.</returns>
    internal IEnumerable<UI> Matches(UI root, Locator locator)
    {
        var condition = locator.ToCondition();
        int pid = pinnedProcess().GetValueOrDefault();
        if (locator.Kind == LocatorKind.AutomationId && root.Current.NativeWindowHandle != 0)
        {
            // Windows lists the controls that have a window at once. Asking a large ribbon or grid for all its items can take many seconds.
            var own = Usable(EmbeddedWindows.Own(root.Current.NativeWindowHandle, pid)
                .SelectMany(window => UI.FromHandle(window).FindAll(TreeScope.Element, condition).Cast<UI>()), locator).ToList();
            if (own.Count > 0) return own;
        }
        return Usable(EmbeddedWindows.FindAround(root, condition, EmbeddedWindows.In(EmbeddedWindows.HandleOf(root), pid)), locator);
    }

    /// <summary>Keeps the controls with exactly the text of the locator that belong to the pinned process and are on the screen.</summary>
    /// <param name="controls">The controls that Windows found.</param>
    /// <param name="locator">The controls to find.</param>
    /// <returns>The controls that may be used.</returns>
    private IEnumerable<UI> Usable(IEnumerable<UI> controls, Locator locator) => controls
        .Where(e => locator.Accepts(e.Current.Name, e.Current.AutomationId)).Where(e => WindowRules.IsUsable(e.Current.ProcessId, pinnedProcess(), () => e.Current.IsOffscreen));

    /// <summary>A control in an open menu. Windows shows a menu in a window of its own, without a title, outside the window that opened it.</summary>
    /// <param name="locator">The control to find.</param>
    /// <returns>The control, or null when there is none.</returns>
    private UI? InMenus(Locator locator) => One(EmbeddedWindows.Menus(pinnedProcess().GetValueOrDefault())
        .SelectMany(menu => Matches(UI.FromHandle(menu), locator)));

    /// <summary>Walks the scopes of the locator from the main window and then looks for the control. The result is looked up anew every time.</summary>
    /// <param name="target">The control to find, with its scopes.</param>
    /// <param name="mainWindow">The handle of the main window.</param>
    /// <returns>Where the search led.</returns>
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
        var control = Find(current, target);
        // An open menu belongs to the whole window, so it is only searched for a target without a scope.
        if (control == null && target.Ancestors.IsEmpty) control = InMenus(target);
        return new Resolution(control, capture, false);
    }
}
