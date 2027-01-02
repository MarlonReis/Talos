using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.MSTest;

namespace TalosStep.Tests;

/// <summary>Checks a feature with its own code: how sentences find their steps, what reaches the screen and what each message says.</summary>
[TestClass]
public sealed class FeatureTestTests
{
    private sealed class RecordingContext : TestContext
    {
        public List<string> Lines { get; } = [];
        public List<(MessageLevel Level, string Text)> Messages { get; } = [];
        public override IDictionary<string, object?> Properties { get; } = new Dictionary<string, object?>();
        public override void AddResultFile(string fileName) { }
        public override void DisplayMessage(MessageLevel messageLevel, string message) => Messages.Add((messageLevel, message));
        public override void Write(string? message) { }
        public override void Write(string format, params object?[] args) { }
        public override void WriteLine(string? message) => Lines.Add(message!);
        public override void WriteLine(string format, params object?[] args) { }
    }

    private sealed class Code(Action<FeatureSteps> steps) : FeatureTest
    {
        protected override void Steps(FeatureSteps steps1) => steps(steps1);
    }

    private const string Header = "Feature: Shop\n@S-1\nScenario: One\n";

    private static FeatureBook Book(string steps, Action<FeatureSteps> code) => FeatureTest.Read(new Code(code), "Shop.feature", Header + steps);

    private static async Task<List<Command>> Run(string steps, Action<FeatureSteps> code)
    {
        var session = InMemorySession.Immediate();
        var context = new RecordingContext();
        await Execute(context, Book(steps, code), session);
        return session.Seen;
    }

    // Every call uses a new key, because a feature is read only once for each class.
    private static Task Execute(TestContext context, FeatureBook book, InMemorySession session, Type? key = null, TimeSpan? limit = null) =>
        FeatureTest.RunAsync(context, key ?? Unique(), () => book, "S-1", () => Talos.Configure().StepTimeout(limit ?? TimeSpan.FromSeconds(5))
            .PollEvery(TimeSpan.FromMilliseconds(5)).WithSessions(new InMemorySessions(session)).Build());

    private static int _keys;
    private static Type Unique()
    {
        var type = typeof(int);
        for (int depth = Interlocked.Increment(ref _keys); depth > 0; depth--) type = type.MakeArrayType();
        return type;
    }

    private static async Task<string> Problem(string steps, Action<FeatureSteps> code)
    {
        var session = InMemorySession.Immediate();
        var error = await Assert.ThrowsExactlyAsync<AssertFailedException>(() => Execute(new RecordingContext(), Book(steps, code), session));
        Assert.AreEqual(0, session.Seen.Count, "A mistake must be reported before anything runs.");
        return error.Message.ReplaceLineEndings("\n");
    }

    private static string[] Shown(IEnumerable<Command> commands) => [.. commands.Select(c => $"{c.Origin.Keyword} {c.Operation} {c.Selector} {c.Argument}".TrimEnd())];

    [TestMethod]
    public async Task Run_SentencesWithTextsAndNumbers_SendTheirValuesInOrder()
    {
        var seen = await Run("Given the screen is open\nAnd \"Ana\" buys 3 of \"\"\nWhen I scroll to 40 percent\nThen I see \"9,00\"\nBut not -5", steps => steps
            .Given("the screen is open", screen => screen.ShouldBeEnabled("#Buy"))
            .Given("{string} buys {int} of {string}", (screen, name, count, item) => screen.Fill("#Name", name).Fill("#Count", count).Fill("#Item", item))
            .When("I scroll to {int} percent", (screen, percent) => screen.Scroll("#List", percent))
            .Then("I see {string}", (screen, total) => screen.ShouldDisplay("Total: " + total))
            .Then("not {int}", (screen, number) => screen.ShouldNotDisplay($"{number + 1}")));
        CollectionAssert.AreEqual(new[]
        {
            "Given Enabled #Buy", "Given Fill #Name Ana", "Given Fill #Count 3", "Given Fill #Item", "When Scroll #List 40", "Then Display Total: 9,00", "Then Missing -4"
        }, Shown(seen));
        Assert.AreEqual(new StepOrigin("Given", "\"Ana\" buys 3 of \"\"", "Shop.feature", 5, null, 3), seen[1].Origin);
    }

    [TestMethod]
    public async Task Run_AnExampleOfAnOutline_KnowsTheLineOfTheSentenceAndTheLineOfItsRow()
    {
        const string outline = "Feature: Shop\nScenario Outline: Prices\nWhen I pay <total>\nExamples:\n| caseId | total |\n| S-0 | 5 |\n| S-1 | 9 |\n";
        var session = InMemorySession.Immediate();
        await Execute(new RecordingContext(), FeatureTest.Read(new Code(s => s.When("I pay {int}", (screen, total) => screen.Fill("#Total", total))), "Shop.feature", outline), session);
        Assert.AreEqual("When Fill #Total 9", Shown(session.Seen).Single());
        Assert.AreEqual(new StepOrigin("When", "I pay 9", "Shop.feature", 3, 7, 2), session.Seen[0].Origin);
    }

    [TestMethod]
    public async Task Run_EveryNumberOfValuesInEveryPhase_ReachesTheRightNames()
    {
        var lines = new List<string>();
        string Sentence(string phase, int count) => $"{phase} {phase} {count}" + string.Concat(Enumerable.Range(1, count).Select(i => $" \"{i}\""));
        string text = string.Join("\n", new[] { "Given", "When", "Then" }.SelectMany(phase => Enumerable.Range(1, 4).Select(count => Sentence(phase, count))));
        await Run(text + "\nThen end", s => s
            .Given("Given 1 {string}", (_, a) => lines.Add("" + a)).Given("Given 2 {string} {string}", (_, a, b) => lines.Add("" + a + b))
            .Given("Given 3 {string} {string} {string}", (_, a, b, c) => lines.Add("" + a + b + c)).Given("Given 4 {string} {string} {string} {string}", (_, a, b, c, d) => lines.Add("" + a + b + c + d))
            .When("When 1 {string}", (_, a) => lines.Add("" + a)).When("When 2 {string} {string}", (_, a, b) => lines.Add("" + a + b))
            .When("When 3 {string} {string} {string}", (_, a, b, c) => lines.Add("" + a + b + c)).When("When 4 {string} {string} {string} {string}", (_, a, b, c, d) => lines.Add("" + a + b + c + d))
            .Then("Then 1 {string}", (_, a) => lines.Add("" + a)).Then("Then 2 {string} {string}", (_, a, b) => lines.Add("" + a + b))
            .Then("Then 3 {string} {string} {string}", (_, a, b, c) => lines.Add("" + a + b + c)).Then("Then 4 {string} {string} {string} {string}", (_, a, b, c, d) => lines.Add("" + a + b + c + d))
            .Then("end", screen => screen.ShouldDisplay("End")));
        Assert.AreEqual("1,12,123,1234,1,12,123,1234,1,12,123,1234", string.Join(",", lines));
    }

    [TestMethod]
    public async Task Run_ATable_RunsTheStepOnceForEachRowAndReadsCellsByColumn()
    {
        const string table = "\n| item | qty |\n| Pen | 2 |\n| Ink | 1 |\n";
        var seen = await Run($"Given stock{table}Given stock of \"A\"{table}Given 1 to 2{table}When add{table}When add to \"B\"{table}When 3 to 4{table}Then see{table}Then see in \"C\"{table}Then 5 to 6{table}", s => s
            .GivenEachRow("stock", (screen, row) => screen.Fill(row["item"], row["qty"]))
            .GivenEachRow("stock of {string}", (screen, row, shop) => screen.Fill(shop, row["qty"]))
            .GivenEachRow("{int} to {int}", (screen, row, a, b) => screen.Fill(row["item"], a + "-" + b))
            .WhenEachRow("add", (screen, row) => screen.Click(row["item"]))
            .WhenEachRow("add to {string}", (screen, row, shop) => screen.Select(shop, row["item"]))
            .WhenEachRow("{int} to {int}", (screen, row, a, b) => screen.Click($"{row["item"]}{a}{b}"))
            .ThenEachRow("see", (screen, row) => screen.ShouldHaveValue(row["item"], row["qty"]))
            .ThenEachRow("see in {string}", (screen, row, shop) => screen.ShouldHaveValue(shop, row["qty"]))
            .ThenEachRow("{int} to {int}", (screen, row, a, b) => screen.ShouldDisplay($"{row["item"]}{a}{b}")));
        CollectionAssert.AreEqual(new[]
        {
            "Given Fill Pen 2", "Given Fill Ink 1", "Given Fill A 2", "Given Fill A 1", "Given Fill Pen 1-2", "Given Fill Ink 1-2",
            "When Click Pen", "When Click Ink", "When Select B Pen", "When Select B Ink", "When Click Pen34", "When Click Ink34",
            "Then Value Pen 2", "Then Value Ink 1", "Then Value C 2", "Then Value C 1", "Then Display Pen56", "Then Display Ink56"
        }, Shown(seen));
    }

    [TestMethod]
    public async Task Run_ADocString_IsTheLastValue()
    {
        var seen = await Run("When I send to \"Ana\"\n\"\"\"\nline 1\nline 2\n\"\"\"", s => s.When("I send to {string}", (screen, name, text) => screen.Fill(name, text)));
        Assert.AreEqual("When Fill Ana line 1\nline 2", Shown(seen).Single());
    }

    [TestMethod]
    public async Task Run_TheSameSentenceInTwoFeatures_UsesTheStepOfItsOwnFeature()
    {
        Assert.AreEqual("When Click #A", Shown(await Run("When I save", s => s.When("I save", screen => screen.Click("#A")))).Single());
        Assert.AreEqual("When Click #B", Shown(await Run("When I save", s => s.When("I save", screen => screen.Click("#B")))).Single());
    }

    [TestMethod]
    public async Task Run_SentencesWithoutAStep_ShowTheLineAndTheCodeToPasteAndRunNothing()
    {
        string problem = await Problem("Given I save\nAnd the total is \"9,00\"\nWhen I add 2 items\nAnd I add 5 items", s => s.When("I save", screen => screen.Click("#Save")));
        Assert.AreEqual("""
            Shop.feature, line 4: Given I save
            This sentence has no step for Given. Line LINE of Shop.cs has it as When.
            Shop.feature, line 5: And the total is "9,00"
            This sentence has no step.
            Shop.feature, line 6: When I add 2 items
            This sentence has no step.
            Shop.feature, line 7: And I add 5 items
            This sentence has no step.
            Add to Shop.cs:
                .Given("I save", screen => screen.Click("#ControlId"))
                .Given("the total is {string}", (screen, value) => screen.Fill("#ControlId", value))
                .When("I add {int} items", (screen, value) => screen.Fill("#ControlId", value))
            """.ReplaceLineEndings("\n"), System.Text.RegularExpressions.Regex.Replace(problem, @"Line \d+", "Line LINE"));
    }

    [TestMethod]
    [DataRow("Then I see it", ".Then(\"I see it\", screen => screen.ShouldDisplay(\"text on the screen\"))")]
    [DataRow("Then \"a\" has 2 and 1,5 or v2", ".Then(\"{string} has {int} and 1,5 or v2\", (screen, value1, value2) => screen.ShouldDisplay(value2))")]
    [DataRow("When the path is C:\\x with a \" alone", ".When(\"the path is C:\\\\x with a \\\" alone\", screen => screen.Click(\"#ControlId\"))")]
    [DataRow("Then the list\n| a \\| b |\n| 1 |", ".ThenEachRow(\"the list\", (screen, row) => screen.ShouldDisplay(row[\"a | b\"]))")]
    [DataRow("Given stock of \"x\"\n| a |\n| 1 |", ".GivenEachRow(\"stock of {string}\", (screen, row, value) => screen.Fill(\"#ControlId\", row[\"a\"]))")]
    [DataRow("Given the text\n\"\"\"\nx\n\"\"\"", ".Given(\"the text\", (screen, value) => screen.Fill(\"#ControlId\", value))")]
    public async Task Suggest_AnyKindOfSentence_GivesALineThatCompilesAndIsTheRightStep(string sentence, string expected)
    {
        string problem = await Problem(sentence, _ => { });
        Assert.AreEqual(expected, problem.Split('\n')[^1].Trim());
        FeaturePairTests.Compile($"class C : TalosStep.MSTest.FeatureTest {{ protected override void Steps(TalosStep.FeatureSteps steps) => steps{expected}; }}");
    }

    [TestMethod]
    [DataRow("When I add \"x\"", 0, "gives 1 value(s) and the step takes 0. Write one name for each value after \"screen\".")]
    [DataRow("When I add \"x\"\n| a |\n| 1 |", 1, "The sentence has a table. Use WhenEachRow, which runs once for each row.")]
    [DataRow("When I add \"x\"", 2, "WhenEachRow needs a table with a header and at least one row below the sentence.")]
    [DataRow("When I add \"x\"\n| a |", 2, "WhenEachRow needs a table with a header and at least one row below the sentence.")]
    [DataRow("When I add \"x\"\n| a |\n| 1 |", 2, "gives 1 value(s) and the step takes 0. Write one name for each value after \"row\".")]
    public async Task Run_ASentenceThatDoesNotFitItsStep_ExplainsHowToWriteTheStep(string sentence, int shape, string expected)
    {
        string problem = await Problem(sentence, s => _ = shape switch
        {
            0 => s.When("I add {string}", screen => screen.Click("#Add")),
            1 => s.When("I add {string}", (screen, item) => screen.Click(item)),
            _ => s.WhenEachRow("I add {string}", (screen, row) => screen.Click(row["a"]))
        });
        StringAssert.StartsWith(problem, "Shop.feature, line 4: When I add \"x\"\nShop.cs, line ");
        StringAssert.EndsWith(problem, expected);
    }

    [TestMethod]
    public async Task Run_TwoStepsForOneSentence_NamesBothLines()
    {
        string problem = await Problem("When I add \"x\"", s => s
            .When("I add {string}", (screen, item) => screen.Click(item))
            .When("I add \"x\"", screen => screen.Click("#X")));
        StringAssert.Matches(problem, new(@"\AShop\.feature, line 4: When I add ""x""\nShop\.cs has more than one step for this sentence, in the lines \d+ and \d+\. Keep only one\.\z"));
    }

    [TestMethod]
    public async Task Run_AStepThatReadsAnUnknownColumnOrANumberThatIsNone_NamesTheLineAndTheReason()
    {
        string column = await Problem("Then see\n| a | b |\n| 1 | 2 |", s => s.ThenEachRow("see", (screen, row) => screen.ShouldDisplay(row["c"])));
        StringAssert.StartsWith(column, "Shop.feature, line 4: Then see\nThe step in Shop.cs, line ");
        StringAssert.EndsWith(column, "failed: The table has no column \"c\". Its columns are: a, b.");
        string number = await Problem("When scroll \"far\"", s => s.When("scroll {string}", (screen, percent) => screen.Scroll("#L", percent)));
        StringAssert.EndsWith(number, "failed: \"far\" is not a whole number that fits.");
    }

    [TestMethod]
    public async Task Run_AStepThatNoSentenceUses_WarnsOnceAndPasses()
    {
        var book = Book("When I save", s => s.When("I save", screen => screen.Click("#Save")).Then("I see {string}", (screen, text) => screen.ShouldDisplay(text)));
        var context = new RecordingContext();
        var key = Unique();
        await Execute(context, book, InMemorySession.Immediate(), key);
        await Execute(context, book, InMemorySession.Immediate(), key);
        var (level, text) = context.Messages.Single();
        Assert.AreEqual(MessageLevel.Warning, level);
        StringAssert.Matches(text, new(@"\AShop\.cs, line \d+: no sentence of Shop\.feature uses this step: Then I see \{string}\. Remove the step or correct its sentence\.\z"));
    }

    [TestMethod]
    public async Task Run_ACheckThatNeverPasses_PointsToTheSentenceAndUsesTheWordsOfTheCode()
    {
        var context = new RecordingContext();
        var book = Book("When I save\nThen I see \"9,00\"", s => s.When("I save", screen => screen.Click("#Save")).Then("I see {string}", (screen, text) => screen.ShouldDisplay(text)));
        var error = await Assert.ThrowsExactlyAsync<AssertFailedException>(() => Execute(context, book, InMemorySession.Delayed(Operation.Display, int.MaxValue), limit: TimeSpan.FromMilliseconds(40)));
        Assert.AreEqual("Shop.feature, line 5: Then I see \"9,00\"\nShouldDisplay \"9,00\" did not happen in time. Step deadline exceeded.", error.Message.ReplaceLineEndings("\n"));
        Assert.AreEqual("S-1 - One\n  Shop.feature:4  When I save  =>  Click \"#Save\"  [Passed]\n  Shop.feature:5  Then I see \"9,00\"  =>  ShouldDisplay \"9,00\"  [TimeoutException]",
            context.Lines.Single().ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public async Task Run_AnActionThatFailsOrAnApplicationThatDoesNotOpen_SaysWhichOne()
    {
        var book = Book("When I save", s => s.When("I save", screen => screen.Click("#Save")));
        var failing = new InMemorySession((_, _, _) => throw new NotSupportedException("No button."));
        var error = await Assert.ThrowsExactlyAsync<AssertFailedException>(() => Execute(new RecordingContext(), book, failing));
        Assert.AreEqual("Shop.feature, line 4: When I save\nClick \"#Save\" failed. No button.", error.Message.ReplaceLineEndings("\n"));
        error = await Assert.ThrowsExactlyAsync<AssertFailedException>(() => FeatureTest.RunAsync(new RecordingContext(), Unique(), () => book, "S-1",
            () => Talos.Configure().WithSessions(new InMemorySessions(failing, (_, _) => throw new IOException("The door is closed."))).Build()));
        Assert.AreEqual("Shop.feature: the scenario could not run. The door is closed.", error.Message);
        Assert.AreEqual("Shop.feature: the scenario could not run. Cancelled", book.Explain(new(new("r", "c", 1), Outcome.Cancelled, [], null, null, [])));
    }

    [TestMethod]
    public async Task Run_TheGeneratedClassOfAProject_FindsItsSettingsAndReadsTheFeatureOnce()
    {
        using var project = new FeaturePairTests.Project();
        project.Write("Order.feature", Header + "When I save\n@S-2\nScenario: Two\nWhen I save");
        project.Write("Order.cs", """
            using TalosStep; using TalosStep.MSTest;
            public class Order : FeatureTest
            {
                public static int Reads;
                protected override void Steps(FeatureSteps steps)
                {
                    Reads++;
                    steps.When("I save", screen => screen.Click("#Save")).When("nobody writes this", screen => screen.Click("#Other"));
                }
            }
            """);
        project.Write("Setup.cs", """
            using System.Threading; using System.Threading.Tasks; using TalosStep; using TalosStep.Core;
            public class Setup : TalosSetup
            {
                protected override void Configure(SuiteBuilder suite) => suite.WithSessions(new Memory());
            }
            public class Memory : IUiSessionFactory, IUiSession
            {
                public static int Clicks;
                public ValueTask<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token) => new(this);
                public ValueTask<Probe> TryAsync(Command command, CancellationToken token) { Clicks++; return new(Probe.Complete); }
                public ValueTask DisposeAsync() => default;
            }
            """);
        Assert.AreEqual(0, project.Build().Exit);
        var assembly = FeaturePairTests.Compile(project.Sources());
        var suite = assembly.GetType("OrderFeatureTests")!;
        var context = new RecordingContext();
        foreach (string method in new[] { "Case_S_1", "Case_S_2" })
        {
            object test = Activator.CreateInstance(suite)!;
            suite.GetProperty("TestContext")!.SetValue(test, context);
            await (Task)suite.GetMethod(method)!.Invoke(test, null)!;
        }
        Assert.AreEqual((1, 2, 1), (assembly.GetType("Order")!.GetField("Reads")!.GetValue(null), assembly.GetType("Memory")!.GetField("Clicks")!.GetValue(null), context.Messages.Count));
    }
}

/// <summary>Checks the settings that a project writes once.</summary>
[TestClass]
public sealed class TalosSetupTests
{
    private abstract class Unfinished : TalosSetup { }
    private sealed class First : TalosSetup { protected override void Configure(SuiteBuilder suite) => suite.StepTimeout(TimeSpan.Zero).WithSessionsForTest(InMemorySession.Immediate()); }
    private sealed class Second : TalosSetup { protected override void Configure(SuiteBuilder suite) => suite.MainWindow("Code").WithSessionsForTest(InMemorySession.Immediate()); }

    [TestMethod]
    public void Find_OneClass_CreatesIt() => Assert.IsInstanceOfType<Second>(TalosSetup.Find([typeof(string), typeof(Unfinished), typeof(Second)]));

    [TestMethod]
    public void Find_NoClassOrSeveral_ExplainsWhatToDo()
    {
        StringAssert.StartsWith(Assert.ThrowsExactly<FeatureProblem>(() => TalosSetup.Find([typeof(Unfinished)])).Message, "This project has no settings. Create one file");
        Assert.AreEqual("This project has more than one class with settings: First, Second. Keep only one.",
            Assert.ThrowsExactly<FeatureProblem>(() => TalosSetup.Find([typeof(Second), typeof(First)])).Message);
    }

    [TestMethod]
    public void Build_AnInvalidSetting_NamesTheClassAndTheSetting() =>
        Assert.AreEqual("The settings in the class First do not work: Invalid settings: stepTimeoutMs",
            Assert.ThrowsExactly<FeatureProblem>(() => new First().Build(AppContext.BaseDirectory)).Message);

    [TestMethod]
    public void Build_WithASettingsFile_ReadsItAndLetsTheCodeOverrideIt()
    {
        string folder = Directory.CreateTempSubdirectory("talos-setup-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "talosstep.json"), "{\"mainWindow\":\"File\",\"stepTimeoutMs\":1234}");
            var options = new Second().Build(folder).Options;
            Assert.AreEqual(("Code", 1234), (options.MainWindow, options.StepTimeoutMs));
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void From_ARelativeApplication_StartsAtTheFolderOfTheTestProgram()
    {
        string folder = Directory.CreateTempSubdirectory("talos-setup-").FullName;
        try
        {
            string file = Path.Combine(folder, "Shop.exe");
            File.WriteAllText(file, "");
            SuiteBuilder Fake(string path) => Talos.Configure().Application(path).WithSessions(new InMemorySessions(InMemorySession.Immediate())).From(folder);
            Assert.AreEqual(file, Fake("Shop.exe").Build().Options.Application);
            Assert.AreEqual(file, Fake(file).Build().Options.Application);
            Assert.ThrowsExactly<ArgumentException>(() => Fake("Other.exe").Build());
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task OutsideWindows_ReplacesTheDesktopOnlyOnOtherSystems()
    {
        var spare = InMemorySession.Immediate();
        var main = InMemorySession.Immediate();
        SuiteBuilder Suite(bool windows) => Talos.Configure().Application("absent.exe").OutsideWindows(new InMemorySessions(spare), windows);
        Assert.IsNull(Suite(false).Build().Options.Application);
        await Suite(false).Build().Direct().Click("#A").RunAsync();
        Assert.AreEqual(1, spare.Calls(Operation.Click));
        Assert.ThrowsExactly<ArgumentException>(() => Suite(true).Build());
        // Sessions and executors that the caller chose for every system win.
        await Talos.Configure().OutsideWindows(new InMemorySessions(spare), false).WithSessions(new InMemorySessions(main)).Build().Direct().Click("#B").RunAsync();
        Assert.AreEqual((1, 1), (spare.Calls(Operation.Click), main.Calls(Operation.Click)));
        var executor = new PlanRunner(new InMemorySessions(main), new RunLimits(), TimeProvider.System);
        await Talos.Configure().OutsideWindows(new InMemorySessions(spare), false).WithExecutor(executor).Build().Direct().Click("#C").RunAsync();
        Assert.AreEqual((1, 2), (spare.Calls(Operation.Click), main.Calls(Operation.Click)));
        // The public method asks the system. On Windows the desktop stays, so only the other systems can build without an application.
        var chosen = Talos.Configure().OutsideWindows(new InMemorySessions(spare));
        if (OperatingSystem.IsWindows()) Assert.ThrowsExactly<ArgumentException>(() => chosen.Build());
        else Assert.IsNotNull(chosen.Build());
    }
}

internal static class SetupExtensions
{
    /// <summary>An in-memory application on every system, without a program to check.</summary>
    public static SuiteBuilder WithSessionsForTest(this SuiteBuilder suite, InMemorySession session) => suite.OutsideWindows(new InMemorySessions(session), false);
}
