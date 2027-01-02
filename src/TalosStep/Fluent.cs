using System.Globalization;

namespace TalosStep;

/// <summary>The commands that change the screen. Each one only adds a step to the plan. Nothing happens until <c>RunAsync</c>.</summary>
/// <typeparam name="T">The type that every command returns, so calls can be chained.</typeparam>
/// <remarks>
/// <para>
/// A selector that starts with <c>#</c> is an automation ID, for example <c>#XmlPath</c>. Any other selector is the exact accessible
/// name, for example <c>Validate</c>. Letter case and accents count.
/// </para>
/// <para>
/// An action waits until its control is ready, sends its input once and never sends it again. More than one matching control fails the
/// step with <c>AmbiguousElement</c>.
/// </para>
/// <para><b>Tip:</b> Prefer automation IDs. They stay the same when a label is translated or rewritten.</para>
/// </remarks>
public interface IActions<T>
{
    /// <summary>Replaces the text of a control.</summary>
    /// <param name="selector">The text control: <c>#automationId</c> or the exact accessible name.</param>
    /// <param name="text">The new text. It never appears in the evidence log.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>
    /// <para>
    /// The step waits while the control is missing, disabled or read-only. A control without the UI Automation Value pattern fails with
    /// <see cref="NotSupportedException"/>.
    /// </para>
    /// <para>
    /// <b>Tip:</b> Screenshots hide edit boxes on their own. Add <see cref="EvidenceBuilder.Mask"/> for any other control that shows
    /// the value.
    /// </para>
    /// </remarks>
    /// <example>
    /// Type a path.
    /// <code language="csharp">
    /// await Talos.Window("XML Validator").Fill("#XmlPath", @"C:\QA\valid.xml").ShouldHaveValue("#XmlPath", @"C:\QA\valid.xml").RunAsync();
    /// </code>
    /// </example>
    T Fill(string selector,string text);

    /// <summary>Presses a button once, or invokes another control that supports it.</summary>
    /// <param name="selector">The control: <c>#automationId</c> or the exact accessible name.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>
    /// <para>
    /// The step waits while the control is missing or disabled. It does not move the mouse, so another window in front does not matter.
    /// A control without the UI Automation Invoke pattern fails with <see cref="NotSupportedException"/>.
    /// </para>
    /// <para><b>Tip:</b> Follow a click with a check. The check waits for the effect, so a <c>Thread.Sleep</c> is never needed.</para>
    /// </remarks>
    /// <example>
    /// Click and wait for the effect.
    /// <code language="csharp">
    /// await Talos.Window("XML Validator").Click("#Validate").ShouldDisplay("Accepted").RunAsync();
    /// </code>
    /// </example>
    T Click(string selector);

    /// <summary>Selects one item of a list, combo box, tree or tab control.</summary>
    /// <param name="selector">The control that holds the item: <c>#automationId</c> or the exact accessible name.</param>
    /// <param name="item">The item: its exact accessible name or <c>#automationId</c>. A label with the same text does not count.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>The step waits while the control or the item is missing.</remarks>
    /// <example>
    /// Choose a country.
    /// <code language="csharp">
    /// await Talos.Window("Registration").Select("#Country", "Brazil").RunAsync();
    /// </code>
    /// </example>
    T Select(string selector,string item);

    /// <summary>Puts a check box in the requested state. A box that already has that state is left alone.</summary>
    /// <param name="selector">The check box: <c>#automationId</c> or the exact accessible name.</param>
    /// <param name="value">True to check it. False to clear it.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>A box in the third, undefined state fails with <see cref="NotSupportedException"/>.</remarks>
    /// <example>
    /// Check one box and clear another.
    /// <code language="csharp">
    /// await Talos.Window("Registration").SetChecked("#Terms").SetChecked("#Newsletter", false).RunAsync();
    /// </code>
    /// </example>
    T SetChecked(string selector,bool value=true);

    /// <summary>Scrolls a control to a vertical position.</summary>
    /// <param name="selector">The scrollable control: <c>#automationId</c> or the exact accessible name.</param>
    /// <param name="verticalPercent">The position from 0, the top, to 100, the bottom.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="verticalPercent"/> is below 0 or above 100.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks><b>Tip:</b> Use it when a check needs a control that is off the screen. An off-screen control does not count as displayed.</remarks>
    /// <example>
    /// Reach the end of a page.
    /// <code language="csharp">
    /// await Talos.Window("Registration").Scroll("#Page", 100).ShouldDisplay("Save").RunAsync();
    /// </code>
    /// </example>
    T Scroll(string selector,int verticalPercent);

    /// <summary>Limits the commands of a callback to one panel. Use it when two controls have the same name.</summary>
    /// <param name="panel">The panel: <c>#automationId</c> or the exact accessible name.</param>
    /// <param name="action">Adds the commands. It runs at once, while the plan is built. Scopes can be nested.</param>
    /// <returns>The same object, outside the panel again.</returns>
    /// <exception cref="ArgumentException"><paramref name="panel"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="action"/> adds a command.</exception>
    /// <example>
    /// Choose one of two buttons called Save.
    /// <code language="csharp">
    /// await Talos.Window("Registration")
    ///     .Within("Address", panel => panel.Fill("#Street", "Main Street").Click("Save"))
    ///     .RunAsync();
    /// </code>
    /// </example>
    T Within(string panel,Action<IUiActions> action);

    /// <summary>Sends the commands of a callback to a dialog that the main window opened.</summary>
    /// <param name="title">The exact title of the dialog, or its <c>#automationId</c>.</param>
    /// <param name="action">Adds the commands. It runs at once, while the plan is built.</param>
    /// <returns>The same object, back in the main window.</returns>
    /// <exception cref="ArgumentException"><paramref name="title"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="action"/> adds a command.</exception>
    /// <remarks>The commands wait until the dialog opens. While a modal dialog is open, actions on the main window wait too.</remarks>
    /// <example>
    /// Confirm a question.
    /// <code language="csharp">
    /// await Talos.Window("Registration")
    ///     .Click("#Delete")
    ///     .InDialog("Confirmation", dialog => dialog.Click("Yes"))
    ///     .ShouldNotDisplay("Address 1")
    ///     .RunAsync();
    /// </code>
    /// </example>
    T InDialog(string title,Action<IUiActions> action);

    /// <summary>Waits for another window of the same application and makes it the main window of the next commands.</summary>
    /// <param name="window">The exact title of the window, or its <c>#automationId</c>.</param>
    /// <returns>The same object, now in the new window.</returns>
    /// <exception cref="ArgumentException"><paramref name="window"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran, or the call is inside <c>Within</c> or <c>InDialog</c>.</exception>
    /// <remarks>
    /// <para>
    /// The old window may close before the new one opens. The step waits, up to the step limit, for a visible window of the process under test.
    /// A window of another process is never used.
    /// </para>
    /// <para><b>Tip:</b> Use it after a login. For a notice that the current window opened, use <see cref="InDialog"/>.</para>
    /// </remarks>
    /// <example>
    /// Continue in the window that opens after the login.
    /// <code language="csharp">
    /// await Talos.Window("Login")
    ///     .Click("#Enter")
    ///     .SwitchToWindow("#MainForm")
    ///     .ShouldDisplay("Welcome")
    ///     .RunAsync();
    /// </code>
    /// </example>
    T SwitchToWindow(string window);

    /// <summary>Saves a picture of the test window at this point, with the protected controls hidden.</summary>
    /// <param name="name">
    /// The name of the picture, used once in each attempt. The file is <c>shot-{name}.png</c>. See <see cref="AttemptId.Validate"/> for
    /// the accepted characters.
    /// </param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a safe file name.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks><b>Tip:</b> Put it after a check. The picture then shows the finished screen.</remarks>
    /// <example>
    /// Keep a picture of the accepted document.
    /// <code language="csharp">
    /// await Talos.Window("XML Validator").Click("#Validate").ShouldDisplay("Accepted").CaptureScreenshot("accepted").RunAsync();
    /// </code>
    /// </example>
    T CaptureScreenshot(string name);
}

/// <summary>The commands that only read the screen. Each one waits until its condition is true or the time of the step runs out.</summary>
/// <typeparam name="T">The type that every command returns, so calls can be chained.</typeparam>
/// <remarks>
/// <para>
/// Selectors follow the same rules as in <see cref="IActions{T}"/>. A check that runs out of time ends the attempt with <see
/// cref="TimeoutException"/>.
/// </para>
/// <para><b>Tip:</b> Check what a user would see. A check never needs a pause before it, because it waits by itself.</para>
/// </remarks>
public interface IChecks<T>
{
    /// <summary>Waits until a control is on the screen.</summary>
    /// <param name="selector">The control: <c>#automationId</c> or the exact accessible name. The text of a label is its accessible name.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>
    /// The control may be disabled, but it must not be off the screen. Part of a text is not enough: <c>Accepted</c> does not match
    /// <c>Accepted with warnings</c>.
    /// </remarks>
    /// <example>
    /// Wait for a message.
    /// <code language="csharp">
    /// await Talos.Window("XML Validator").Click("#Validate").ShouldDisplay("XML validated").RunAsync();
    /// </code>
    /// </example>
    T ShouldDisplay(string selector);

    /// <summary>Waits until no matching control is on the screen.</summary>
    /// <param name="selector">The control: <c>#automationId</c> or the exact accessible name.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>
    /// <b>Tip:</b> It passes at once when the control has not appeared yet. Check first for something that shows the work has ended.
    /// </remarks>
    /// <example>
    /// Check the result first and the absence of an error after it.
    /// <code language="csharp">
    /// await Talos.Window("XML Validator").Click("#Validate").ShouldDisplay("Accepted").ShouldNotDisplay("Invalid XML").RunAsync();
    /// </code>
    /// </example>
    T ShouldNotDisplay(string selector);

    /// <summary>Waits until a control holds an exact text.</summary>
    /// <param name="selector">The control: <c>#automationId</c> or the exact accessible name.</param>
    /// <param name="expected">The whole text. Letter case and spaces count.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>
    /// The control must be enabled and support the UI Automation Value pattern, as a text box does. For a label use <see
    /// cref="ShouldDisplay"/>.
    /// </remarks>
    /// <example>
    /// Check a field that the application fills in.
    /// <code language="csharp">
    /// await Talos.Window("Registration").Click("#FindAddress").ShouldHaveValue("#City", "Joinville").RunAsync();
    /// </code>
    /// </example>
    T ShouldHaveValue(string selector,string expected);

    /// <summary>Waits until a control accepts input.</summary>
    /// <param name="selector">The control: <c>#automationId</c> or the exact accessible name.</param>
    /// <returns>The same object, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="selector"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks><b>Tip:</b> It is not needed before an action, because actions already wait for an enabled control.</remarks>
    /// <example>
    /// Check that a button becomes available.
    /// <code language="csharp">
    /// await Talos.Window("Registration").SetChecked("#Terms").ShouldBeEnabled("#Continue").RunAsync();
    /// </code>
    /// </example>
    T ShouldBeEnabled(string selector);
}

/// <summary>
/// The actions allowed inside <c>Given</c>, <c>When</c>, a panel or a dialog. Checks are not offered here, so a step cannot mix the
/// two.
/// </summary>
public interface IUiActions : IActions<IUiActions> { }

/// <summary>The checks allowed inside <c>Then</c>. Actions are not offered here, so a check can never change the application.</summary>
public interface IAssertions : IChecks<IAssertions> { }

/// <summary>
/// The screen inside a <c>Given</c> or <c>When</c> of <see cref="FeatureSteps"/>. It offers actions and checks, because a <c>Given</c>
/// often waits for the screen before it types.
/// </summary>
public interface IScreen : IActions<IScreen>,IChecks<IScreen> { }

/// <summary>A finished plan. It can run once.</summary>
/// <remarks>
/// <para>Which method to choose:</para>
/// <code language="text">
/// RunAsync      a failure throws      use it in a test method
/// TryRunAsync   a failure is returned use it to log or to compare results
/// </code>
/// </remarks>
public interface IExecutable
{
    /// <summary>Starts the application, runs every step and throws when the attempt does not pass.</summary>
    /// <param name="cancellationToken">Cancels the attempt. The application is still closed.</param>
    /// <returns>The result of an attempt that passed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The plan is empty or already ran. A step also throws it when its selector is ambiguous.
    /// </exception>
    /// <exception cref="TimeoutException">The application, a step or the attempt ran out of time.</exception>
    /// <exception cref="DispatchException">Input may have been sent, but its effect is unknown.</exception>
    /// <exception cref="InfrastructureException">The desktop or the evidence is not available.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <remarks>The first failure is thrown with its original stack trace. To try again, build a new plan.</remarks>
    /// <example>
    /// Use it inside a test method.
    /// <code language="csharp">
    /// var result = await Talos.Window("XML Validator").Click("#Validate").ShouldDisplay("Accepted").RunAsync();
    /// Console.WriteLine(result.Manifest);
    /// </code>
    /// </example>
    Task<RunResult> RunAsync(CancellationToken cancellationToken=default);

    /// <summary>Runs the plan like <see cref="RunAsync"/>, but returns a failed attempt instead of throwing.</summary>
    /// <param name="cancellationToken">Cancels the attempt. The application is still closed.</param>
    /// <returns>The result, whatever the outcome. The first failure is in <see cref="RunResult.Error"/>.</returns>
    /// <exception cref="InvalidOperationException">The plan is empty or already ran.</exception>
    /// <remarks>
    /// <b>Tip:</b> Always look at the result. A failed attempt does not fail the test by itself. Call <see
    /// cref="RunResult.EnsureSuccess"/> when you are done.
    /// </remarks>
    /// <example>
    /// Print the evidence of a failure and then fail the test.
    /// <code language="csharp">
    /// var result = await Talos.Window("XML Validator").ShouldDisplay("Accepted").TryRunAsync();
    /// if (result.Status != Outcome.Passed) Console.WriteLine($"{result.Status}: {result.Manifest}");
    /// result.EnsureSuccess();
    /// </code>
    /// </example>
    Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default);
}

/// <summary>A test written as a plain list of actions and checks, without sentences.</summary>
/// <remarks>
/// <b>Tip:</b> Use it for short technical tests. Use <see cref="Suite.Scenario"/> when people who do not read code will read the test.
/// </remarks>
public interface IDirect : IActions<IDirect>,IChecks<IDirect>,IExecutable { }

/// <summary>The start of a scenario. The only next step is <see cref="Given"/>.</summary>
/// <remarks>
/// <para>The order that the compiler enforces:</para>
/// <code language="text">
/// Given --> [And | But]* --> When --> [And | But]* --> Then --> [And | But]* --> RunAsync
/// actions                    actions                   checks only
/// </code>
/// </remarks>
public interface IScenarioStart
{
    /// <summary>Describes the starting point and prepares it.</summary>
    /// <param name="text">The sentence, without the word Given.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <returns>The next choices: And, But or When.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    /// <example>
    /// Write a whole scenario.
    /// <code language="csharp">
    /// var suite = Talos.Configure().Application(@"C:\QA\PayrollDemo.exe").MainWindow("XML Validator").Build();
    /// await suite.Scenario("XML-001", "Accept a valid XML document")
    ///     .Given("I have a valid XML document", ui => ui.Fill("#XmlPath", @"C:\QA\valid.xml"))
    ///     .When("I validate the file", ui => ui.Click("#Validate"))
    ///     .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
    ///     .RunAsync();
    /// </code>
    /// </example>
    IGiven Given(string text,Action<IUiActions> step);
}

/// <summary>A scenario that is still describing its starting point.</summary>
public interface IGiven
{
    /// <summary>Adds one more part to the starting point.</summary>
    /// <param name="text">The sentence, without the word And.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <returns>The same choices again.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IGiven And(string text,Action<IUiActions> step);

    /// <summary>Adds an exception to the starting point. It works like <see cref="And"/> and only reads better.</summary>
    /// <param name="text">The sentence, without the word But.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <returns>The same choices again.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IGiven But(string text,Action<IUiActions> step);

    /// <summary>Describes the action under test.</summary>
    /// <param name="text">The sentence, without the word When.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <returns>The next choices: And, But or Then.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    /// <remarks><b>Tip:</b> Keep one main action here. A scenario with several usually hides several tests.</remarks>
    IWhen When(string text,Action<IUiActions> step);
}

/// <summary>A scenario that is describing the action under test.</summary>
public interface IWhen
{
    /// <summary>Adds one more part to the action.</summary>
    /// <param name="text">The sentence, without the word And.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <returns>The same choices again.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IWhen And(string text,Action<IUiActions> step);

    /// <summary>Adds an exception to the action. It works like <see cref="And"/> and only reads better.</summary>
    /// <param name="text">The sentence, without the word But.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <returns>The same choices again.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IWhen But(string text,Action<IUiActions> step);

    /// <summary>Describes the expected result. Only checks are allowed.</summary>
    /// <param name="text">The sentence, without the word Then.</param>
    /// <param name="step">Adds the checks. It runs at once, while the plan is built.</param>
    /// <returns>The next choices: And, But or run the scenario.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IThen Then(string text,Action<IAssertions> step);
}

/// <summary>A scenario that is complete. Add more checks or run it.</summary>
public interface IThen : IExecutable
{
    /// <summary>Adds one more expected result.</summary>
    /// <param name="text">The sentence, without the word And.</param>
    /// <param name="step">Adds the checks. It runs at once, while the plan is built.</param>
    /// <returns>The same choices again.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IThen And(string text,Action<IAssertions> step);

    /// <summary>Adds an exception to the expected result, such as a message that must not appear.</summary>
    /// <param name="text">The sentence, without the word But.</param>
    /// <param name="step">Adds the checks. It runs at once, while the plan is built.</param>
    /// <returns>The same choices again.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran and <paramref name="step"/> adds a command.</exception>
    IThen But(string text,Action<IAssertions> step);
}

/// <summary>The list of commands behind every fluent form. It is filled first and then runs once.</summary>
/// <param name="id">The identity of the attempt.</param>
/// <param name="executor">Runs the commands.</param>
internal sealed class Plan(AttemptId id,IPlanExecutor executor)
{
    /// <summary>The commands in order. It is also the lock that protects this plan.</summary>
    private readonly List<Command> _commands=[];
    /// <summary>1 after the plan was handed to the executor.</summary>
    private int _started;

    /// <summary>Adds a command at the end.</summary>
    /// <param name="command">The command to add.</param>
    /// <exception cref="ArgumentException">Its selector is blank.</exception>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    public void Add(Command command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Selector);
        lock (_commands)
        {
            if (_started!=0) throw new InvalidOperationException("Plan already consumed.");
            _commands.Add(command);
        }
    }

    /// <summary>Hands a copy of the commands to the executor.</summary>
    /// <param name="strict">True to throw when the attempt does not pass.</param>
    /// <param name="token">Cancels the attempt.</param>
    /// <returns>The result of the attempt.</returns>
    /// <exception cref="InvalidOperationException">The plan is empty or already ran.</exception>
    public async Task<RunResult> RunAsync(bool strict,CancellationToken token)
    {
        Command[] snapshot;
        lock (_commands)
        {
            if (_commands.Count==0 || Interlocked.Exchange(ref _started,1)!=0)
                throw new InvalidOperationException("The plan is empty or already consumed.");
            snapshot=_commands.ToArray();
        }
        var result=await executor.ExecuteAsync(id,snapshot,token).ConfigureAwait(false);
        return strict ? result.EnsureSuccess() : result;
    }
}

/// <summary>
/// Implements every action and check by adding a command to the plan. The derived types only decide which of them a caller can see.
/// </summary>
/// <typeparam name="T">The interface that the derived type implements and that every call returns.</typeparam>
/// <param name="plan">Receives the commands.</param>
/// <param name="source">The origin of every command added here.</param>
/// <param name="parents">The scopes of every command added here, from the outside in.</param>
internal abstract class Commands<T>(Plan plan,StepOrigin source,Scope[] parents) : IActions<T>,IChecks<T>
{
    /// <summary>Adds one command with the origin and the scopes of this object.</summary>
    /// <param name="op">What to do.</param>
    /// <param name="selector">The control.</param>
    /// <param name="argument">The value, or null.</param>
    /// <returns>This object.</returns>
    private T Add(Operation op,string selector,string? argument=null)
    {
        plan.Add(new(op,selector,argument,parents,source));
        return (T)(object)this;
    }

    /// <summary>Runs a callback with one more scope.</summary>
    /// <param name="selector">The panel or dialog.</param>
    /// <param name="dialog">True for a dialog.</param>
    /// <param name="action">Adds the commands of the scope.</param>
    /// <returns>This object, without the new scope.</returns>
    private T Group(string selector,bool dialog,Action<IUiActions> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        action(new Actions(plan,source,[..parents,new Scope(selector,dialog)]));
        return (T)(object)this;
    }

    /// <inheritdoc/>
    public T Fill(string selector,string text)=>Add(Operation.Fill,selector,text);
    /// <inheritdoc/>
    public T Click(string selector)=>Add(Operation.Click,selector);
    /// <inheritdoc/>
    public T Select(string selector,string item)=>Add(Operation.Select,selector,item);
    /// <inheritdoc/>
    public T SetChecked(string selector,bool value)=>Add(Operation.SetChecked,selector,value.ToString());
    /// <inheritdoc/>
    public T Scroll(string selector,int verticalPercent)=>verticalPercent is >=0 and <=100
        ? Add(Operation.Scroll,selector,verticalPercent.ToString(CultureInfo.InvariantCulture)) : throw new ArgumentOutOfRangeException(nameof(verticalPercent));
    /// <inheritdoc/>
    public T Within(string panel,Action<IUiActions> action)=>Group(panel,false,action);
    /// <inheritdoc/>
    public T InDialog(string title,Action<IUiActions> action)=>Group(title,true,action);
    /// <inheritdoc/>
    public T SwitchToWindow(string window)=>parents.Length==0
        ? Add(Operation.Window,window) : throw new InvalidOperationException("Call SwitchToWindow outside a panel or dialog.");
    /// <inheritdoc/>
    public T CaptureScreenshot(string name)=>Add(Operation.Screenshot,AttemptId.Validate(name));
    /// <inheritdoc/>
    public T ShouldDisplay(string selector)=>Add(Operation.Display,selector);
    /// <inheritdoc/>
    public T ShouldNotDisplay(string selector)=>Add(Operation.Missing,selector);
    /// <inheritdoc/>
    public T ShouldHaveValue(string selector,string expected)=>Add(Operation.Value,selector,expected);
    /// <inheritdoc/>
    public T ShouldBeEnabled(string selector)=>Add(Operation.Enabled,selector);
}

/// <summary>Offers only actions, for one step or scope.</summary>
/// <param name="plan">Receives the commands.</param>
/// <param name="origin">The origin of the commands.</param>
/// <param name="parents">The scopes of the commands, from the outside in.</param>
internal sealed class Actions(Plan plan,StepOrigin origin,Scope[] parents) : Commands<IUiActions>(plan,origin,parents),IUiActions { }

/// <summary>Offers only checks, for one step.</summary>
/// <param name="plan">Receives the commands.</param>
/// <param name="origin">The origin of the commands.</param>
internal sealed class Assertions(Plan plan,StepOrigin origin) : Commands<IAssertions>(plan,origin,[]),IAssertions { }

/// <summary>Offers actions and checks together, for one step of a feature file.</summary>
/// <param name="plan">Receives the commands.</param>
/// <param name="origin">The origin of the commands.</param>
internal sealed class Screen(Plan plan,StepOrigin origin) : Commands<IScreen>(plan,origin,[]),IScreen { }

/// <summary>Offers actions and checks together, and runs the plan.</summary>
internal sealed class Direct : Commands<IDirect>,IDirect
{
    /// <summary>The plan that receives the commands.</summary>
    private readonly Plan _plan;

    /// <summary>Creates the direct form of a plan.</summary>
    /// <param name="plan">Receives the commands.</param>
    internal Direct(Plan plan):base(plan,new("Direct","Direct action"),[])=>_plan=plan;
    /// <inheritdoc/>
    public Task<RunResult> RunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(true,cancellationToken);
    /// <inheritdoc/>
    public Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(false,cancellationToken);
}

/// <summary>Implements every stage of a scenario. Each method returns the interface of the next stage, so the compiler enforces the order.</summary>
/// <param name="plan">Receives the commands.</param>
internal sealed class Scenario(Plan plan) : IScenarioStart,IGiven,IWhen,IThen
{
    /// <summary>Adds the actions of a <c>Given</c> or <c>When</c> step.</summary>
    /// <param name="phase">The phase that the reports show.</param>
    /// <param name="text">The sentence.</param>
    /// <param name="step">Adds the actions.</param>
    /// <returns>This object.</returns>
    private Scenario Act(string phase,string text,Action<IUiActions> step)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        step(new Actions(plan,new(phase,text),[]));
        return this;
    }

    /// <summary>Adds the checks of a <c>Then</c> step.</summary>
    /// <param name="text">The sentence.</param>
    /// <param name="step">Adds the checks.</param>
    /// <returns>This object.</returns>
    private Scenario Check(string text,Action<IAssertions> step)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        step(new Assertions(plan,new("Then",text)));
        return this;
    }

    /// <inheritdoc/>
    public IGiven Given(string text,Action<IUiActions> step)=>Act("Given",text,step);
    /// <inheritdoc/>
    IGiven IGiven.And(string text,Action<IUiActions> step)=>Act("Given",text,step);
    /// <inheritdoc/>
    IGiven IGiven.But(string text,Action<IUiActions> step)=>Act("Given",text,step);
    /// <inheritdoc/>
    public IWhen When(string text,Action<IUiActions> step)=>Act("When",text,step);
    /// <inheritdoc/>
    IWhen IWhen.And(string text,Action<IUiActions> step)=>Act("When",text,step);
    /// <inheritdoc/>
    IWhen IWhen.But(string text,Action<IUiActions> step)=>Act("When",text,step);
    /// <inheritdoc/>
    public IThen Then(string text,Action<IAssertions> step)=>Check(text,step);
    /// <inheritdoc/>
    IThen IThen.And(string text,Action<IAssertions> step)=>Check(text,step);
    /// <inheritdoc/>
    IThen IThen.But(string text,Action<IAssertions> step)=>Check(text,step);
    /// <inheritdoc/>
    public Task<RunResult> RunAsync(CancellationToken cancellationToken=default)=>plan.RunAsync(true,cancellationToken);
    /// <inheritdoc/>
    public Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default)=>plan.RunAsync(false,cancellationToken);
}
