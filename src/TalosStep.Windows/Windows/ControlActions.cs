using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>
/// What a prepared action tells the driver. Either the step is already decided (<see cref="Immediate"/>), for example a value that is
/// already right, or there is one thing to send (<see cref="Send"/>). Preparing never sends input, so it is safe to repeat.
/// </summary>
internal readonly record struct Prepared(Probe? Immediate, Action? Send)
{
    public static Prepared Finished(Probe probe) => new(probe, null);
    public static Prepared Input(Action send) => new(null, send);
}

/// <summary>One kind of action on a control that was already found. A new kind of action is a new class and nothing else changes.</summary>
internal interface IControlAction
{
    Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find);
}

/// <summary>
/// The actions the framework can take, each through the UI Automation pattern made for it. An action needs the control to support that pattern
/// and to be in a suitable state. It never uses the mouse position, the keyboard focus or the clipboard.
/// </summary>
internal static class ControlActions
{
    // Only items that are meant to be chosen. A label with the same text is not an item.
    internal static readonly ImmutableArray<ControlType> SelectableItems =
        [ControlType.ListItem, ControlType.DataItem, ControlType.TreeItem, ControlType.TabItem, ControlType.RadioButton, ControlType.MenuItem];

    private static readonly Dictionary<Operation, IControlAction> _byOperation = new()
    {
        [Operation.Value] = new ReadValue(),
        [Operation.Click] = new InvokeControl(),
        [Operation.Fill] = new FillControl(),
        [Operation.Select] = new SelectItem(),
        [Operation.SetChecked] = new SetToggle(),
        [Operation.Scroll] = new ScrollControl()
    };

    /// <summary>The action for an operation, or null when the operation is not an input operation.</summary>
    public static IControlAction? For(Operation operation) => _byOperation.GetValueOrDefault(operation);

    private static T Pattern<T>(UI element, AutomationPattern pattern) where T : class =>
        element.TryGetCurrentPattern(pattern, out var obj) && obj is T result ? result :
            throw new NotSupportedException("The control does not support the requested action.");

    private sealed class ReadValue : IControlAction
    {
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find) =>
            Prepared.Finished(Pattern<ValuePattern>(control, ValuePattern.Pattern).Current.Value == command.Argument ? Probe.Complete : Probe.Retry);
    }

    private sealed class InvokeControl : IControlAction
    {
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find) =>
            Prepared.Input(Pattern<InvokePattern>(control, InvokePattern.Pattern).Invoke);
    }

    private sealed class FillControl : IControlAction
    {
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var value = Pattern<ValuePattern>(control, ValuePattern.Pattern);
            // A read-only field is never written. The step waits in case it becomes editable.
            if (value.Current.IsReadOnly) return Prepared.Finished(Probe.Retry);
            return Prepared.Input(() => value.SetValue(command.Argument!));
        }
    }

    private sealed class SelectItem : IControlAction
    {
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var item = find(control, Locator.For(command.Argument!, SelectableItems));
            if (item == null) return Prepared.Finished(Probe.Retry);
            return Prepared.Input(Pattern<SelectionItemPattern>(item, SelectionItemPattern.Pattern).Select);
        }
    }

    private sealed class SetToggle : IControlAction
    {
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var toggle = Pattern<TogglePattern>(control, TogglePattern.Pattern);
            if (toggle.Current.ToggleState == ToggleState.Indeterminate) throw new NotSupportedException("Three-state toggle.");
            // Asking for the state the control already has sends nothing, so the step can be repeated without a second toggle.
            if ((toggle.Current.ToggleState == ToggleState.On) == bool.Parse(command.Argument!)) return Prepared.Finished(Probe.Complete);
            return Prepared.Input(toggle.Toggle);
        }
    }

    private sealed class ScrollControl : IControlAction
    {
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var scroll = Pattern<ScrollPattern>(control, ScrollPattern.Pattern);
            return Prepared.Input(() => scroll.SetScrollPercent(ScrollPattern.NoScroll, double.Parse(command.Argument!, CultureInfo.InvariantCulture)));
        }
    }
}
