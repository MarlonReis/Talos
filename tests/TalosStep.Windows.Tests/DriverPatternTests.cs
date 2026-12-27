using System.Diagnostics;
using System.Windows.Automation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
[TestCategory("Desktop")]
public sealed class DriverPatternTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed class ControlsApp : IDisposable
    {
        public Process Process { get; }
        public WindowDriver Driver { get; }
        private readonly CancellationToken _token;

        private ControlsApp(Process process, WindowDriver driver, CancellationToken token) => (Process, Driver, _token) = (process, driver, token);

        public static async Task<ControlsApp> StartAsync(CancellationToken token, Func<Settings, Settings>? tweak = null)
        {
            var process = Process.Start(new ProcessStartInfo(Fixture.Demo, "--controls") { UseShellExecute = false })!;
            var settings = new Settings
            {
                Application = Fixture.Demo, MainWindow = "Controls", ReadyControl = "#State",
                EvidenceDirectory = Fixture.Evidence, OpenTimeoutMs = 20000, PollMs = 50
            };
            var driver = new WindowDriver(tweak?.Invoke(settings) ?? settings, process.Id);
            var app = new ControlsApp(process, driver, token);
            try
            {
                await driver.OpenAsync(TimeProvider.System, token);
                return app;
            }
            catch
            {
                app.Dispose();
                throw;
            }
        }

        public ValueTask<Probe> Try(Operation operation, string selector, string? argument = null, params Scope[] scopes) =>
            Driver.TryAsync(new Command(operation, selector, argument, scopes, new StepOrigin("When", "step")), _token);

        /// <summary>Starts the application when opening it is expected to work. A failure to open is then a failed assertion.</summary>
        public static Task<ControlsApp> OpenedAsync(CancellationToken token) => Expect.SucceedsAsync(() => StartAsync(token));

        /// <summary>One query that is expected to give an answer. An exception is then a failed assertion, not an error of the test itself.</summary>
        public Task<Probe> Observe(Operation operation, string selector, string? argument = null, params Scope[] scopes) =>
            Expect.SucceedsAsync(() => Try(operation, selector, argument, scopes).AsTask());

        /// <summary>Repeats a read-only check until it completes, the way the polling engine would.</summary>
        public async Task Eventually(string selector, Operation operation = Operation.Display, string? argument = null)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (await Observe(operation, selector, argument) != Probe.Complete)
            {
                if (DateTime.UtcNow > until) Assert.Fail("Never observed " + selector);
                await Task.Delay(50, _token);
            }
        }

        public AutomationElement Element(string id) => AutomationElement.FromHandle(Process.MainWindowHandle)
            .FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id))!;

        public void Dispose()
        {
            Driver.Dispose();
            try { if (!Process.HasExited) Process.Kill(true); } catch (InvalidOperationException) { }
            Process.Dispose();
        }
    }

    [TestMethod]
    public async Task TextIsWrittenAndReadBack()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Value, "#Name", "initial"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Value, "#Name", "changed"));
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Fill, "#Name", "changed"));
        await app.Eventually("#Name", Operation.Value, "changed");
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Value, "#Name", "initial"));
    }

    [TestMethod]
    public async Task AReadOnlyFieldIsNeverWritten()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Fill, "#Locked", "overwrite"));
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Value, "#Locked", "fixed"));
    }

    [TestMethod]
    public async Task ADisabledControlIsVisibleButNeverUsed()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Display, "#Disabled"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Enabled, "#Disabled"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Click, "#Disabled"));
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Enabled, "#Name"));
    }

    [TestMethod]
    public async Task AbsentControlsAndScopesRetryUntilTheyAppear()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Missing, "#Nothing"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Missing, "#Name"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Display, "#Nothing"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Click, "#Nothing"));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Display, "#Name", null, new Scope("#Nothing", false)));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Display, "#Name", null, new Scope("Nothing", true)));
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Display, "#Name", null, new Scope("#Countries", false)),
            "A control outside the scope is not found inside it.");
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Missing, "#Name", null, new Scope("#Nothing", false)),
            "A scope that is not there yet proves nothing about what it contains.");
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Display, "Chile", null, new Scope("#Countries", false)));
    }

    [TestMethod]
    public async Task AnItemIsChosenByItsVisibleText()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Observe(Operation.Select, "#Countries", "Atlantis"));
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Select, "#Countries", "Chile"));
        await app.Eventually("Selected Chile");
    }

    [TestMethod]
    public async Task CheckBoxesAreSetToAWantedStateWithoutExtraToggles()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.SetChecked, "#Agree", "True"));
        await app.Eventually("Agree on");
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.SetChecked, "#Agree", "True"));
        await Task.Delay(200, TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Display, "Agree on"), "Asking for the current state must not toggle it.");
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.SetChecked, "#Agree", "False"));
        await app.Eventually("Agree off");
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.SetChecked, "#Agree", "False"));
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Display, "Agree off"));
    }

    [TestMethod]
    public async Task AThreeStateCheckBoxIsRefused()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await app.Try(Operation.SetChecked, "#Maybe", "True"));
        Assert.AreEqual("Three-state toggle.", failure.Message);
    }

    [TestMethod]
    public async Task AScrollAreaMovesToTheRequestedPercentage()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Scroll, "#Scroller", "50"));
        var pattern = (ScrollPattern)app.Element("Scroller").GetCurrentPattern(ScrollPattern.Pattern);
        Assert.AreEqual(50, pattern.Current.VerticalScrollPercent, 1.0);
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Scroll, "#Scroller", "0"));
        Assert.AreEqual(0, ((ScrollPattern)app.Element("Scroller").GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticalScrollPercent, 1.0);
    }

    [TestMethod]
    [DataRow(Operation.Fill, "x")]
    [DataRow(Operation.Click, null)]
    [DataRow(Operation.Select, "x")]
    [DataRow(Operation.SetChecked, "True")]
    [DataRow(Operation.Scroll, "10")]
    [DataRow(Operation.Value, "x")]
    public async Task AnActionTheControlCannotPerformIsAnErrorNotARetry(Operation operation, string? argument)
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        // A selection needs an item that exists but cannot be selected: a menu item, which can be invoked and expanded but never selected.
        string target = operation == Operation.Select ? "#Menu" : "#Plain";
        if (operation == Operation.Select) argument = "File";
        var failure = await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await app.Try(operation, target, argument));
        Assert.AreEqual("The control does not support the requested action.", failure.Message);
    }

    [TestMethod]
    [DataRow(Operation.Fixture)]
    [DataRow(Operation.Screenshot)]
    public async Task OperationsThatAreNotInputAreRejected(Operation operation)
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await app.Try(operation, "#Name"));
        Assert.AreEqual("Unknown input operation.", failure.Message);
    }

    [TestMethod]
    public async Task ACancelledStepNeverReachesTheControl()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await app.Driver.TryAsync(new Command(Operation.Fill, "#Name", "never", [], new StepOrigin("When", "x")), new CancellationToken(true)));
        Assert.AreEqual(Probe.Complete, await app.Observe(Operation.Value, "#Name", "initial"));
    }

    [TestMethod]
    public async Task ALostWindowIsAnInfrastructureFailureNotARetry()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        app.Process.Kill(true);
        await app.Process.WaitForExitAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<InfrastructureException>(async () => await app.Try(Operation.Display, "#Name"));
        Assert.AreEqual("Target identity changed.", failure.Message);
    }

    [TestMethod]
    public async Task CaptureRunsOnTheWorkerAgainstTheVerifiedWindow()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        var (handle, owner) = await app.Driver.CaptureAsync((h, pid) => (h, pid), TestContext.CancellationToken);
        Assert.AreNotEqual(0, handle);
        Assert.AreEqual(app.Process.Id, owner);
        app.Process.Kill(true);
        await app.Process.WaitForExitAsync(TestContext.CancellationToken);
        await Assert.ThrowsExactlyAsync<InfrastructureException>(() => app.Driver.CaptureAsync((h, pid) => pid, TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task OpeningWaitsForTheWindowAndReportsATimeoutWhenItNeverComes()
    {
        var wrongTitle = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            ControlsApp.StartAsync(TestContext.CancellationToken, s => s with { MainWindow = "No such window", OpenTimeoutMs = 700 }));
        Assert.AreEqual("Main window readiness deadline exceeded.", wrongTitle.Message);
        Assert.IsInstanceOfType<OperationCanceledException>(wrongTitle.InnerException);
        // The window needs a moment to appear, so the ready control is only searched for after the title matched.
        await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            ControlsApp.StartAsync(TestContext.CancellationToken, s => s with { ReadyControl = "#NeverReady", OpenTimeoutMs = 6000 }));
    }

    [TestMethod]
    public async Task OpeningStopsAtOnceWhenTheCallerCancels()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        source.CancelAfter(400);
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ControlsApp.StartAsync(source.Token, s => s with { MainWindow = "No such window", OpenTimeoutMs = 30000 }));
        Assert.IsNotInstanceOfType<TimeoutException>(failure);
    }

    [TestMethod]
    public async Task TheApplicationPathMustMatchWhenNoProcessWasRequested()
    {
        using var process = Process.Start(new ProcessStartInfo(Fixture.Demo, "--controls") { UseShellExecute = false })!;
        try
        {
            var settings = new Settings
            {
                Application = Fixture.Helper, MainWindow = "Controls", ReadyControl = "#State", OpenTimeoutMs = 800, PollMs = 50,
                EvidenceDirectory = Fixture.Evidence
            };
            using var wrongApplication = new WindowDriver(settings, null);
            await Assert.ThrowsExactlyAsync<TimeoutException>(() => wrongApplication.OpenAsync(TimeProvider.System, TestContext.CancellationToken));
            using var rightApplication = new WindowDriver(settings with { Application = Fixture.Demo, OpenTimeoutMs = 20000 }, null);
            await Expect.SucceedsAsync(() => rightApplication.OpenAsync(TimeProvider.System, TestContext.CancellationToken));
            Assert.AreEqual(Probe.Complete, await rightApplication.TryAsync(
                new Command(Operation.Display, "#Name", null, [], new StepOrigin("Then", "x")), TestContext.CancellationToken));
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    [TestMethod]
    public async Task SwitchToWindow_AfterTheFirstWindowClosed_ContinuesInTheNewOne()
    {
        using var process = Process.Start(new ProcessStartInfo(Fixture.Helper, "login") { UseShellExecute = false })!;
        try
        {
            var settings = new Settings { Application = Fixture.Helper, MainWindow = "#LoginForm", OpenTimeoutMs = 20000, PollMs = 50, EvidenceDirectory = Fixture.Evidence };
            using var driver = new WindowDriver(settings, process.Id);
            await Expect.SucceedsAsync(() => driver.OpenAsync(TimeProvider.System, TestContext.CancellationToken));
            Task<Probe> Try(Operation operation, string selector) => Expect.SucceedsAsync(() => driver.TryAsync(
                new Command(operation, selector, null, [], new StepOrigin("When", "step")), TestContext.CancellationToken).AsTask());

            Assert.AreEqual(Probe.Retry, await Try(Operation.Window, "#MainForm"));
            Assert.AreEqual(Probe.Complete, await Try(Operation.Display, "#Enter"), "A window that was not found changes nothing.");
            Assert.AreEqual(Probe.Complete, await Try(Operation.Click, "#Enter"));

            var until = DateTime.UtcNow.AddSeconds(10);
            while (await Try(Operation.Window, "#MainForm") != Probe.Complete)
            {
                if (DateTime.UtcNow > until) Assert.Fail("The new window was never found.");
                await Task.Delay(50, TestContext.CancellationToken);
            }

            Assert.AreEqual(Probe.Complete, await Try(Operation.Display, "Welcome"));
            process.Refresh();
            Assert.AreEqual(process.MainWindowHandle, await driver.CaptureAsync((window, _) => window, TestContext.CancellationToken));
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    /// <summary>Some applications show a web browser of another process inside their own window.</summary>
    [TestMethod]
    public async Task APartOfAnotherProcess_IsHiddenInThePictureAndNeverSearched()
    {
        using var process = Process.Start(new ProcessStartInfo(Fixture.Helper, "host") { UseShellExecute = false })!;
        try
        {
            var settings = new Settings { Application = Fixture.Helper, MainWindow = "#Host", OpenTimeoutMs = 20000, PollMs = 50, EvidenceDirectory = Fixture.Evidence };
            using var driver = new WindowDriver(settings, process.Id);
            await Expect.SucceedsAsync(() => driver.OpenAsync(TimeProvider.System, TestContext.CancellationToken));
            Task<Probe> Try(Operation operation, string selector, params Scope[] scopes) => Expect.SucceedsAsync(() => driver.TryAsync(
                new Command(operation, selector, null, scopes, new StepOrigin("When", "step")), TestContext.CancellationToken).AsTask());

            process.Refresh();
            nint window = process.MainWindowHandle;
            var until = DateTime.UtcNow.AddSeconds(20);
            while (EmbeddedWindows.In(window, process.Id).Count < 3)
            {
                if (DateTime.UtcNow > until) Assert.Fail("The other process never appeared.");
                await Task.Delay(50, TestContext.CancellationToken);
            }
            await Task.Delay(500, TestContext.CancellationToken);

            Assert.HasCount(3, EmbeddedWindows.In(window, process.Id), "The hidden one and the controls of the guest are not listed.");
            Assert.AreEqual(Probe.Complete, await Try(Operation.Display, "#Near"));
            Assert.AreEqual(Probe.Complete, await Try(Operation.Display, "#Outer"));
            Assert.AreEqual(Probe.Complete, await Try(Operation.Display, "#Near", new Scope("#Outer", false)));
            Assert.AreEqual(Probe.Complete, await Try(Operation.Display, "#Far"), "The control with the same ID in the other process is not a second match.");
            Assert.AreEqual(Probe.Complete, await Try(Operation.Missing, "#Inside"));

            var frame = await Expect.SucceedsAsync(() => driver.CaptureAsync(
                (handle, owner) => WindowCapture.Grab(handle, owner, [], new BlackoutMasker()), TestContext.CancellationToken));
            int red = 0, black = 0;
            for (int at = 0; at < frame.Bgra.Length; at += 4)
            {
                if (frame.Bgra[at] == 0 && frame.Bgra[at + 1] == 0 && frame.Bgra[at + 2] == 255) red++;
                if (frame.Bgra[at] == 0 && frame.Bgra[at + 1] == 0 && frame.Bgra[at + 2] == 0) black++;
            }
            Assert.AreEqual(0, red, "Nothing of the other process may be seen.");
            Assert.IsGreaterThanOrEqualTo(150 * 150 + 40 * 40, black);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    /// <summary>The bar of the window needs more than a second to describe its buttons, like the ribbon of a large application.</summary>
    [TestMethod]
    public async Task ASlowBar_DoesNotHoldUpAnIdOrTheNextPicture()
    {
        using var process = Process.Start(new ProcessStartInfo(Fixture.Helper, "ribbon") { UseShellExecute = false })!;
        try
        {
            using var driver = await RibbonAsync(process);
            process.Refresh();
            nint window = process.MainWindowHandle;
            var watch = Stopwatch.StartNew();
            AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Item 3"));
            var everything = watch.Elapsed;
            Assert.IsGreaterThan(TimeSpan.FromSeconds(1), everything, "The bar of the test application must be slow.");

            watch.Restart();
            Assert.AreEqual(Probe.Complete, await TryAsync(driver, Operation.Display, "#Bar"));
            Assert.AreEqual(Probe.Complete, await TryAsync(driver, Operation.Display, "#State"));
            Assert.IsLessThan(everything, watch.Elapsed);
            Assert.AreEqual(Probe.Complete, await TryAsync(driver, Operation.Display, "Item 3"), "A button without a window is still found.");
            Assert.AreEqual(Probe.Complete, await TryAsync(driver, Operation.Missing, "#Nothing"));

            var parts = new CheckedParts(TimeProvider.System);
            Task<Frame> Grab() => Expect.SucceedsAsync(() => driver.CaptureAsync(
                (handle, owner) => WindowCapture.Grab(handle, owner, [], new BlackoutMasker(), parts), TestContext.CancellationToken));
            var first = await Grab();
            watch.Restart();
            var second = await Grab();
            Assert.IsLessThan(everything, watch.Elapsed, "The bar did not change, so nobody reads it again.");
            CollectionAssert.AreEqual(first.Bgra, second.Bgra);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    [TestMethod]
    public async Task AnItemOfAnOpenMenu_IsFoundAndClicked()
    {
        using var process = Process.Start(new ProcessStartInfo(Fixture.Helper, "ribbon") { UseShellExecute = false })!;
        try
        {
            using var driver = await RibbonAsync(process);
            Assert.AreEqual(Probe.Retry, await TryAsync(driver, Operation.Display, "Payroll"));
            Assert.AreEqual(Probe.Complete, await TryAsync(driver, Operation.Click, "#Application"));
            await EventuallyAsync(driver, Operation.Display, "Payroll");
            Assert.AreEqual(Probe.Retry, await TryAsync(driver, Operation.Display, "Payroll", new Scope("#Bar", false)), "A menu is not inside a panel.");
            await EventuallyAsync(driver, Operation.Click, "Payroll");
            await EventuallyAsync(driver, Operation.Display, "Payroll is open");
            await EventuallyAsync(driver, Operation.Missing, "Payroll");
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    private async Task<WindowDriver> RibbonAsync(Process process)
    {
        var settings = new Settings { Application = Fixture.Helper, MainWindow = "#Main", OpenTimeoutMs = 20000, PollMs = 50, EvidenceDirectory = Fixture.Evidence };
        var driver = new WindowDriver(settings, process.Id);
        await Expect.SucceedsAsync(() => driver.OpenAsync(TimeProvider.System, TestContext.CancellationToken));
        return driver;
    }

    private Task<Probe> TryAsync(WindowDriver driver, Operation operation, string selector, params Scope[] scopes) => Expect.SucceedsAsync(() => driver.TryAsync(
        new Command(operation, selector, null, scopes, new StepOrigin("When", "step")), TestContext.CancellationToken).AsTask());

    private async Task EventuallyAsync(WindowDriver driver, Operation operation, string selector)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (await TryAsync(driver, operation, selector) != Probe.Complete)
        {
            if (DateTime.UtcNow > until) Assert.Fail("Never observed " + selector);
            await Task.Delay(50, TestContext.CancellationToken);
        }
    }

    /// <summary>A control of WPF has no window of its own.</summary>
    [TestMethod]
    public async Task TheWindowOfAControl_IsTheOneThatDrawsIt()
    {
        using var app = await ControlsApp.OpenedAsync(TestContext.CancellationToken);
        app.Process.Refresh();
        Assert.AreEqual(app.Process.MainWindowHandle, EmbeddedWindows.HandleOf(app.Element("Name")));
        Assert.IsEmpty(EmbeddedWindows.In(app.Process.MainWindowHandle, app.Process.Id));
    }
}
