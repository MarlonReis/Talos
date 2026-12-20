using System.Globalization;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
public sealed class ContractTests
{
    private sealed class Fake : IPlanExecutor
    {
        public List<Command> Commands {get;}=[];
        public Task<RunResult> ExecuteAsync(AttemptId id,IReadOnlyList<Command> commands,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Commands.AddRange(commands);
            return Task.FromResult(new RunResult(id,Outcome.Passed,[],null,null,[]));
        }
    }

    [TestMethod]
    public async Task BddExecutionIsDeferredAndSingleUse()
    {
        var fake=new Fake();
        var step=Talos.Configure().WithExecutor(fake).Build().Scenario("X-01","Validate")
            .Given("a file",x=>x.Fill("#Path","á"))
            .And("a second field",x=>x.SetChecked("Selected"))
            .When("sent",x=>x.Click("Submit"))
            .Then("accepted",x=>x.ShouldDisplay("Success"))
            .But("no failure",x=>x.ShouldNotDisplay("Failed"));
        Assert.AreEqual(0,fake.Commands.Count);
        await step.RunAsync();
        Assert.AreEqual(5,fake.Commands.Count);
        Assert.AreEqual("á",fake.Commands[0].Argument);
        Assert.AreEqual("Given",fake.Commands[1].Origin.Keyword);
        Assert.AreEqual("Then",fake.Commands[4].Origin.Keyword);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(()=>step.RunAsync());
        Assert.AreEqual(1,fake.Commands.Count(c=>c.Operation==Operation.Click));
    }

    [TestMethod]
    public async Task ArgumentsAndScopesArePreserved()
    {
        var fake=new Fake();
        var suite=Talos.Configure().WithExecutor(fake).Build();
        await suite.Direct().Within("Address",p=>p.Click("Save")).InDialog("Confirmation",d=>d.Click("Yes"))
            .Select("Country","Brazil").Scroll("#Panel",75).SetChecked("Include",false)
            .ShouldBeEnabled("Save").ShouldHaveValue("Name","Mário").CaptureScreenshot("result").RunAsync();
        Assert.AreEqual(8,fake.Commands.Count);
        Assert.AreEqual(new Scope("Address",false),fake.Commands[0].Scopes[0]);
        Assert.IsTrue(fake.Commands[1].Scopes[0].Dialog);
        Assert.AreEqual(0,fake.Commands[2].Scopes.Count);
        Assert.AreEqual("True",(await Recorded(ui=>ui.SetChecked("Include"))).Argument);
        Assert.AreEqual("75",fake.Commands[3].Argument);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>suite.Direct().Scroll("Panel",-1));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(()=>suite.Direct().RunAsync());
    }

    private static async Task<Command> Recorded(Func<IDirect,IDirect> step)
    {
        var fake=new Fake();
        await step(Talos.Configure().WithExecutor(fake).Build().Direct()).RunAsync();
        return fake.Commands.Single();
    }

    [TestMethod]
    [DataRow("pt-BR")]
    [DataRow("en-US")]
    public void OptionsAreIsolated(string culture)
    {
        var old=CultureInfo.CurrentCulture;
        var path=Path.GetTempFileName();
        const string key="TALOSSTEP_STEP_TIMEOUT_MS";
        string? oldValue=Environment.GetEnvironmentVariable(key);
        try
        {
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(culture);
            File.WriteAllText(path,"{\"stepTimeoutMs\":9000}");
            Environment.SetEnvironmentVariable(key,"7000");
            var builder=Talos.Configure(path).WithExecutor(new Fake());
            var first=builder.Build();
            var second=builder.StepTimeout(TimeSpan.FromSeconds(5)).Evidence(e=>e.AlwaysRecordVideo()).Build();
            Assert.AreEqual(7000,first.Options.StepTimeoutMs);
            Assert.AreEqual(5000,second.Options.StepTimeoutMs);
            Assert.AreEqual(Recording.Always,second.Options.Video);
            Assert.ThrowsExactly<ArgumentException>(()=>builder.PollEvery(TimeSpan.FromSeconds(2)).Build());
        }
        finally
        {
            CultureInfo.CurrentCulture=old;
            Environment.SetEnvironmentVariable(key,oldValue);
            File.Delete(path);
        }
    }

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("pt-BR")]
    public void FrameworkValidationMessages_AreEnglishUnderSupportedCultures(string culture)
    {
        var previous=CultureInfo.CurrentCulture;
        var previousUi=CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture=CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(culture);
            var failure=Assert.ThrowsExactly<ArgumentException>(()=>Talos.Configure()
                .Application("relative.exe").MainWindow("XML Validator").WithExecutor(new Fake()).Build());
            Assert.AreEqual("Invalid settings: application",failure.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture=previous;
            CultureInfo.CurrentUICulture=previousUi;
        }
    }

    [TestMethod]
    public void InvalidFluentChainsMustNotCompile()
    {
        var assemblies=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(Talos).Assembly.Location).Append(typeof(AttemptId).Assembly.Location).Distinct()
            .Select(p=>MetadataReference.CreateFromFile(p)).ToArray();
        Diagnostic[] Errors(string statement)
        {
            var tree=CSharpSyntaxTree.ParseText("using TalosStep; class Consumer { void Example(IAssertions check,IGiven setup, IThen done) { "+statement+"; } }");
            return CSharpCompilation.Create("Contract",[tree],assemblies,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error).ToArray();
        }
        Assert.AreEqual(0,Errors("check.ShouldDisplay(\"OK\"); _ = done.RunAsync()").Length);
        Assert.IsTrue(Errors("check.Click(\"Save\")").Any(x=>x.Id=="CS1061"));
        Assert.IsTrue(Errors("_ = setup.RunAsync()").Any(x=>x.Id=="CS1061"));
    }
}
