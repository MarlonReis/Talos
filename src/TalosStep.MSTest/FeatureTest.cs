using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TalosStep.MSTest;

/// <summary>
/// The code of one feature file. Give the class and its file the name of the feature file and put them in the same folder. The build connects
/// them, so nothing else has to be registered.
/// </summary>
/// <remarks>
/// <para>What belongs together:</para>
/// <code language="text">
/// Features/Discount.feature    what to test
/// Features/Discount.cs         how to do it: class Discount : FeatureTest
/// Setup.cs                     once for each project: class Setup : TalosSetup
/// </code>
/// <para>A character that a C# name cannot have becomes <c>_</c>: the class of <c>gift-card.feature</c> is <c>gift_card</c>.</para>
/// </remarks>
/// <example>
/// The code of <c>Discount.feature</c>.
/// <code language="csharp">
/// public class Discount : FeatureTest
/// {
///     protected override void Steps(FeatureSteps steps) => steps
///         .Given("the coupon is {string}", (screen, coupon) => screen.Fill("#Coupon", coupon))
///         .When("I calculate the total", screen => screen.Click("#Calculate"))
///         .Then("I see the total {string}", (screen, total) => screen.ShouldDisplay("Total: " + total));
/// }
/// </code>
/// </example>
public abstract class FeatureTest
{
    /// <summary>The features that already ran, with their steps. A feature is read once.</summary>
    private static readonly ConcurrentDictionary<Type,Lazy<FeatureBook>> _books=new();
    /// <summary>The settings of each test project. They are built once.</summary>
    private static readonly ConcurrentDictionary<Assembly,Lazy<Suite>> _suites=new();

    /// <summary>Writes the steps of the feature: the same sentences as the feature file, in the same order.</summary>
    /// <param name="steps">Receives the steps.</param>
    protected abstract void Steps(FeatureSteps steps);

    /// <summary>Runs one case. The generated test methods call it. Do not call it yourself.</summary>
    /// <typeparam name="T">The code of the feature.</typeparam>
    /// <param name="context">The context of the running test.</param>
    /// <param name="file">The name of the feature file.</param>
    /// <param name="text">The text of the feature file.</param>
    /// <param name="id">The ID of the case.</param>
    /// <returns>A task that ends with the case. It fails when the case fails.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task RunAsync<T>(TestContext context,string file,string text,string id) where T:FeatureTest,new()=>
        RunAsync(context,typeof(T),()=>Read(new T(),file,text),id,()=>_suites.GetOrAdd(typeof(T).Assembly,
            project=>new(()=>TalosSetup.Find(project).Build(AppContext.BaseDirectory))).Value);

    /// <summary>Joins a feature with the steps of its code.</summary>
    /// <param name="test">The code of the feature.</param>
    /// <param name="file">The name of the feature file.</param>
    /// <param name="text">The text of the feature file.</param>
    /// <returns>The feature with its steps.</returns>
    internal static FeatureBook Read(FeatureTest test,string file,string text)
    {
        var steps=new FeatureSteps();
        test.Steps(steps);
        return new(file,text,steps);
    }

    /// <summary>Runs one case with the settings of the caller.</summary>
    /// <param name="context">The context of the running test.</param>
    /// <param name="key">The class of the feature. Each class is read once.</param>
    /// <param name="read">Reads the feature and its steps.</param>
    /// <param name="id">The ID of the case.</param>
    /// <param name="suite">Gives the settings. It is asked only when every sentence has its step.</param>
    /// <returns>A task that ends with the case.</returns>
    internal static async Task RunAsync(TestContext context,Type key,Func<FeatureBook> read,string id,Func<Suite> suite)
    {
        bool first=false;
        string? problem;
        try
        {
            var book=_books.GetOrAdd(key,_=>new(()=>{first=true;return read();})).Value;
            // The warnings appear once for each feature, with its first case.
            if(first) foreach(string warning in book.Warnings) context.DisplayMessage(MessageLevel.Warning,warning);
            var item=book.Find(id);
            var bound=book.Bind(item);
            var plan=suite().BusinessCase(id);
            book.AddTo(plan,item,bound);
            var result=await plan.TryRunAsync(context.CancellationToken).ConfigureAwait(false);
            context.WriteLine(book.Describe(item,result));
            MsTestEvidence.Attach(context,result);
            problem=book.Explain(result);
        }
        catch(FeatureProblem failure) {problem=failure.Message;}
        if(problem!=null) throw new AssertFailedException(problem);
    }
}
