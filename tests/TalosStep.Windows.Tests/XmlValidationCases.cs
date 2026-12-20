using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;
using TalosStep.Lifecycle;

[assembly: DoNotParallelize]
namespace TalosStep.Integration;

internal static class Fixture
{
    internal static string Root => Environment.GetEnvironmentVariable("TALOSSTEP_ROOT") ??
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
    internal static string Config => new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
    internal static string Demo => Path.Combine(Root,"examples","TalosStep.PayrollDemo","bin",Config,
        "net10.0-windows10.0.19041.0","PayrollDemo.exe");
    internal static string Helper => Path.Combine(Root,"tests","TalosStep.Lifecycle.Checks","bin",Config,
        "net10.0-windows","TalosStep.Lifecycle.Checks.exe");
    /// <summary>A plan for console runs that end at once. A run that never ends is then reported in seconds and not after the default two minutes.</summary>
    internal static TalosStep.Lifecycle.ApplicationLifecycle Prompt() => TalosStep.Lifecycle.ApplicationLifecycle.Configure()
        .Timeouts(TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(10)).Build();
    internal static string Evidence => Environment.GetEnvironmentVariable("TALOSSTEP_EVIDENCE_DIRECTORY") ??
        Path.Combine(Root,"artifacts","evidence");

    /// <summary>Waits until the process owns a visible main window. Unlike WaitForInputIdle this does not depend on startup timing.</summary>
    internal static void WaitForMainWindow(System.Diagnostics.Process process,TimeSpan timeout)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(watch.Elapsed<timeout)
        {
            process.Refresh();
            if(process.HasExited) throw new InvalidOperationException("The process exited before it showed a window.");
            if(process.MainWindowHandle!=0) return;
            Thread.Sleep(50);
        }
        throw new TimeoutException("The process did not show a window in time.");
    }
}

/// <summary>
/// The base of every generated feature class. The generator writes one method per case that calls <see cref="RunCaseAsync"/>.
/// Each feature file has its own class, so its steps never compete with the steps of another file.
/// </summary>
public abstract class FeatureSuite
{
    public TestContext TestContext {get;set;}=null!;

    protected abstract Task RunCaseAsync(string file,string id);

    protected static ScenarioCase Load(string file,string id)=>
        FeatureReader.Read(Path.Combine(AppContext.BaseDirectory,"Features",file)).Single(x=>x.Id==id);
}

public sealed partial class XmlValidationFeatureTests
{
    protected override async Task RunCaseAsync(string file,string id)
    {
        var item=Load(file,id);
        var definitions=XmlStepDefinitions.Create();
        var execute=definitions.Resolve(item);
        var folder=Directory.CreateTempSubdirectory("Talos-xml-");
        try
        {
            string inputName=id switch
            {
                "XML-001"=>"valid.xml",
                "XML-002"=>"empty-id.xml",
                "XML-003"=>"wrong-root.xml",
                "XML-004"=>"malformed.xml",
                "XML-005"=>"deleted.xml",
                _=>throw new InvalidOperationException("Unknown XML case.")
            };
            var plan=Talos.Configure().Application(Fixture.Demo).MainWindow("XML Validator").ReadyWhen("#XmlPath")
                .Evidence(e=>e.Directory(Fixture.Evidence).ScreenshotOnFailure().Mask("XmlPath"))
                .Build().BusinessCase(id);
            await execute(new XmlContext(item,plan,Path.Combine(folder.FullName,inputName)),TestContext.CancellationToken);
            plan.Check(new("Then","Check the click count"),ui=>ui.ShouldDisplay("Clicks: 1"));
            plan.Act(new("Then","Capture the validation status"),ui=>ui.CaptureScreenshot("validation"));
            var result=await plan.TryRunAsync(TestContext.CancellationToken);
            var artifacts=MsTestEvidence.Attach(TestContext,result);
            TestContext.WriteLine($"Case: {id}");
            TestContext.WriteLine($"Feature: {item.Origin.File}");
            TestContext.WriteLine($"Rule: {item.Rule??"none"}");
            TestContext.WriteLine($"Scenario line: {item.Origin.Line}");
            TestContext.WriteLine($"Examples line: {item.Example?.Line.ToString()??"none"}");
            TestContext.WriteLine($"Attempt: {result.Attempt}");
            TestContext.WriteLine($"Outcome: {result.Status}");
            TestContext.WriteLine($"Manifest: {result.Manifest??"unavailable"}");
            foreach(string artifact in artifacts) TestContext.WriteLine($"Artifact: {artifact}");
            Assert.AreEqual(Outcome.Passed,result.Status,result.Error?.GetType().Name??"Unexpected outcome");
        }
        finally {folder.Delete(true);}
    }
}
