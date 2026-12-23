using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.MSTest;

/// <summary>
/// The base of every generated feature class. The build writes one class for each feature file and one test method for each case, and each
/// method calls <see cref="RunCaseAsync"/> with the file and the case ID. You decide in one place how a case runs.
/// </summary>
/// <remarks>
/// <para>Two ways to use it:</para>
/// <code language="text">
/// One class for all files     write a subclass and set TalosStepSuiteBaseType to its name
/// One class for each file     write the other half of the generated class, which is partial
/// </code>
/// <para><b>Tip:</b> Do not add <c>[TestMethod]</c> members that run a case again. Every case ID belongs to one generated method.</para>
/// </remarks>
/// <example>
/// Run every case of the project with one set of step definitions.
/// <code language="csharp">
/// public abstract class DesktopSuite : FeatureSuite
/// {
///     protected override async Task RunCaseAsync(string file, string id)
///     {
///         var item = Load(file, id);
///         var plan = suite.BusinessCase(id);
///         await steps.Bind(item).RunAsync(plan, TestContext.CancellationToken);
///         MsTestEvidence.Attach(TestContext, await plan.TryRunAsync(TestContext.CancellationToken));
///     }
/// }
/// </code>
/// </example>
public abstract class FeatureSuite
{
    /// <summary>The context of the running test. MSTest sets it before each test.</summary>
    public TestContext TestContext {get;set;}=null!;

    /// <summary>Runs one case. The generated test methods call it.</summary>
    /// <param name="file">The name of the feature file, without a folder.</param>
    /// <param name="id">The ID of the case.</param>
    /// <returns>A task that ends with the case. It fails when the case fails.</returns>
    protected abstract Task RunCaseAsync(string file,string id);

    /// <summary>Reads one case from the <c>Features</c> folder next to the test assembly. The build copies the feature files there.</summary>
    /// <param name="file">The name of the feature file, without a folder.</param>
    /// <param name="id">The ID of the case.</param>
    /// <returns>The case with its steps.</returns>
    /// <exception cref="FileNotFoundException">The feature file was not copied to the output folder.</exception>
    /// <exception cref="FormatException">The file is not a valid feature. The message starts with <c>file(line,column)</c>.</exception>
    /// <exception cref="InvalidOperationException">The file has no case with this ID.</exception>
    protected static ScenarioCase Load(string file,string id)=>
        FeatureReader.Read(Path.Combine(AppContext.BaseDirectory,"Features",file)).Single(x=>x.Id==id);
}
