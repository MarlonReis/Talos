using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>
/// What a prepared action tells the driver. Either the step is already decided (<see cref="Immediate"/>), for example a value that is
/// already right, or there is one thing to send (<see cref="Send"/>). Preparing never sends input, so it is safe to repeat.
/// </summary>
/// <param name="Immediate">The answer of a step that is already decided, or null.</param>
/// <param name="Send">Sends the input, or null when there is nothing to send.</param>
internal readonly record struct Prepared(Probe? Immediate, Action? Send)
{
    /// <summary>Creates the answer of a step that needs no input.</summary>
    /// <param name="probe">The answer for the engine.</param>
    /// <returns>The decision.</returns>
    public static Prepared Finished(Probe probe) => new(probe, null);

    /// <summary>Creates the decision to send an input.</summary>
    /// <param name="send">Sends the input. The driver calls it at most once.</param>
    /// <returns>The decision.</returns>
    public static Prepared Input(Action send) => new(null, send);
}

/// <summary>One kind of action on a control that was already found. A new kind of action is a new class and nothing else changes.</summary>
internal interface IControlAction
{
    /// <summary>Looks at the control and decides what to do, without sending anything.</summary>
    /// <param name="control">The control of the step. It exists, is on the screen and is enabled.</param>
    /// <param name="command">The step.</param>
    /// <param name="find">Finds a control below another one, or returns null.</param>
    /// <returns>The answer, or the input to send.</returns>
    /// <exception cref="NotSupportedException">The control cannot do what the step asks, so waiting would not help.</exception>
    Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find);
}

/// <summary>
/// The actions the framework can take, each through the UI Automation pattern made for it. An action needs the control to support that pattern
/// and to be in a suitable state. It never uses the mouse position, the keyboard focus or the clipboard.
/// </summary>
internal static class ControlActions
{
    // Only items that are meant to be chosen. A label with the same text is not an item.
    /// <summary>The control types that count as an item of a list, tree, tab or menu.</summary>
    internal static readonly ImmutableArray<ControlType> SelectableItems =
        [ControlType.ListItem, ControlType.DataItem, ControlType.TreeItem, ControlType.TabItem, ControlType.RadioButton, ControlType.MenuItem];

    /// <summary>The action behind each operation. This registry is the only place to edit for a new kind of input.</summary>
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
    /// <param name="operation">The operation of a step.</param>
    /// <returns>The action, or null.</returns>
    public static IControlAction? For(Operation operation) => _byOperation.GetValueOrDefault(operation);

    /// <summary>Asks a control for the UI Automation pattern that an action needs.</summary>
    /// <typeparam name="T">The type of the pattern.</typeparam>
    /// <param name="element">The control.</param>
    /// <param name="pattern">The identifier of the pattern.</param>
    /// <returns>The pattern.</returns>
    /// <exception cref="NotSupportedException">The control does not have it.</exception>
    private static T Pattern<T>(UI element, AutomationPattern pattern) where T : class =>
        element.TryGetCurrentPattern(pattern, out var obj) && obj is T result ? result :
            throw new NotSupportedException("The control does not support the requested action.");

    /// <summary>Compares the text of a control with the expected text. It never sends input.</summary>
    private sealed class ReadValue : IControlAction
    {
        /// <inheritdoc/>
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find) =>
            Prepared.Finished(Pattern<ValuePattern>(control, ValuePattern.Pattern).Current.Value == command.Argument ? Probe.Complete : Probe.Retry);
    }

    /// <summary>Presses a button or another control with the Invoke pattern.</summary>
    private sealed class InvokeControl : IControlAction
    {
        /// <inheritdoc/>
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find) =>
            Prepared.Input(Pattern<InvokePattern>(control, InvokePattern.Pattern).Invoke);
    }

    /// <summary>Replaces the text of a control through the Value pattern.</summary>
    private sealed class FillControl : IControlAction
    {
        /// <inheritdoc/>
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var value = Pattern<ValuePattern>(control, ValuePattern.Pattern);
            // A read-only field is never written. The step waits in case it becomes editable.
            if (value.Current.IsReadOnly) return Prepared.Finished(Probe.Retry);
            return Prepared.Input(() => value.SetValue(command.Argument!));
        }
    }

    /// <summary>Selects an item below the control through the SelectionItem pattern.</summary>
    private sealed class SelectItem : IControlAction
    {
        /// <inheritdoc/>
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var item = find(control, Locator.For(command.Argument!, SelectableItems));
            if (item == null) return Prepared.Finished(Probe.Retry);
            return Prepared.Input(Pattern<SelectionItemPattern>(item, SelectionItemPattern.Pattern).Select);
        }
    }

    /// <summary>Puts a two-state box in the requested state through the Toggle pattern.</summary>
    private sealed class SetToggle : IControlAction
    {
        /// <inheritdoc/>
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var toggle = Pattern<TogglePattern>(control, TogglePattern.Pattern);
            if (toggle.Current.ToggleState == ToggleState.Indeterminate) throw new NotSupportedException("Three-state toggle.");
            // Asking for the state the control already has sends nothing, so the step can be repeated without a second toggle.
            if ((toggle.Current.ToggleState == ToggleState.On) == bool.Parse(command.Argument!)) return Prepared.Finished(Probe.Complete);
            return Prepared.Input(toggle.Toggle);
        }
    }

    /// <summary>Scrolls a control vertically through the Scroll pattern.</summary>
    private sealed class ScrollControl : IControlAction
    {
        /// <inheritdoc/>
        public Prepared Prepare(UI control, Command command, Func<UI, Locator, UI?> find)
        {
            var scroll = Pattern<ScrollPattern>(control, ScrollPattern.Pattern);
            return Prepared.Input(() => scroll.SetScrollPercent(ScrollPattern.NoScroll, double.Parse(command.Argument!, CultureInfo.InvariantCulture)));
        }
    }
}
