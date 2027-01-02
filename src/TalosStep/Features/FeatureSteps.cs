using System.Runtime.CompilerServices;

namespace TalosStep;

/// <summary>
/// The steps of one feature file: the same sentences, in the same order, each with what it does on the screen. They belong only to that
/// file, so another feature can use the same sentence for something else.
/// </summary>
/// <remarks>
/// <para>How a sentence is written:</para>
/// <code language="text">
/// In the feature file                 In the code
/// Given the coupon is "TALOS10"       .Given("the coupon is {string}", (screen, coupon) => ...)
/// When I add 3 items                  .When("I add {int} items", (screen, count) => ...)
/// And, But                            the same method as the step before them
/// a table below the step              .ThenEachRow("I see the result", (screen, row) => ... row["column"] ...)
/// a Doc String below the step         one more value, after the values of the sentence
/// </code>
/// <para>
/// <b>Tip:</b> Write the sentence in the feature file first and run the test. The message has the line of code that is missing, ready to paste.
/// </para>
/// </remarks>
/// <example>
/// The steps of a small feature.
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
public sealed class FeatureSteps
{
    /// <summary>The steps in the order they were written.</summary>
    private readonly List<StepDefinition> _definitions=[];

    /// <summary>Only the library creates it, one for each feature file.</summary>
    internal FeatureSteps() { }

    /// <summary>The steps in the order they were written.</summary>
    internal IReadOnlyList<StepDefinition> Definitions=>_definitions;

    /// <summary>Adds a step whose commands go to a screen that also accepts input.</summary>
    private FeatureSteps Act(string phase,string sentence,int line,int values,bool eachRow,Action<IScreen,StepValue[],StepRow?> step)=>
        Add(new(phase,sentence,line,values,eachRow,(plan,origin,given,row)=>plan.Use(origin,screen=>step(screen,given,row))));

    /// <summary>Adds a step that only checks.</summary>
    private FeatureSteps Check(string phase,string sentence,int line,int values,bool eachRow,Action<IAssertions,StepValue[],StepRow?> step)=>
        Add(new(phase,sentence,line,values,eachRow,(plan,origin,given,row)=>plan.Check(origin,screen=>step(screen,given,row))));

    /// <summary>Adds one step.</summary>
    private FeatureSteps Add(StepDefinition definition)
    {
        _definitions.Add(definition);
        return this;
    }

    /// <summary>Says what a <c>Given</c> sentence does.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions, or a wait for the screen.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Given(string sentence,Action<IScreen> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,0,false,(screen,_,_)=>step(screen));

    /// <summary>Says what a <c>Given</c> sentence does. The sentence gives one value.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions, or a wait for the screen.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Given(string sentence,Action<IScreen,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,1,false,(screen,v,_)=>step(screen,v[0]));

    /// <summary>Says what a <c>Given</c> sentence does. The sentence gives two values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions, or a wait for the screen.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Given(string sentence,Action<IScreen,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,2,false,(screen,v,_)=>step(screen,v[0],v[1]));

    /// <summary>Says what a <c>Given</c> sentence does. The sentence gives three values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions, or a wait for the screen.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Given(string sentence,Action<IScreen,StepValue,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,3,false,(screen,v,_)=>step(screen,v[0],v[1],v[2]));

    /// <summary>Says what a <c>Given</c> sentence does. The sentence gives four values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions, or a wait for the screen.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Given(string sentence,Action<IScreen,StepValue,StepValue,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,4,false,(screen,v,_)=>step(screen,v[0],v[1],v[2],v[3]));

    /// <summary>Says what a <c>Given</c> sentence does for each row of the table below it.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps GivenEachRow(string sentence,Action<IScreen,StepRow> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,0,true,(screen,_,row)=>step(screen,row!));

    /// <summary>Says what a <c>Given</c> sentence does for each row of the table below it. The sentence gives one value, which is the same for every row.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps GivenEachRow(string sentence,Action<IScreen,StepRow,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,1,true,(screen,v,row)=>step(screen,row!,v[0]));

    /// <summary>Says what a <c>Given</c> sentence does for each row of the table below it. The sentence gives two values, which are the same for every row.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps GivenEachRow(string sentence,Action<IScreen,StepRow,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("Given",sentence,line,2,true,(screen,v,row)=>step(screen,row!,v[0],v[1]));

    /// <summary>Says what a <c>When</c> sentence does.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps When(string sentence,Action<IScreen> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,0,false,(screen,_,_)=>step(screen));

    /// <summary>Says what a <c>When</c> sentence does. The sentence gives one value.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps When(string sentence,Action<IScreen,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,1,false,(screen,v,_)=>step(screen,v[0]));

    /// <summary>Says what a <c>When</c> sentence does. The sentence gives two values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps When(string sentence,Action<IScreen,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,2,false,(screen,v,_)=>step(screen,v[0],v[1]));

    /// <summary>Says what a <c>When</c> sentence does. The sentence gives three values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps When(string sentence,Action<IScreen,StepValue,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,3,false,(screen,v,_)=>step(screen,v[0],v[1],v[2]));

    /// <summary>Says what a <c>When</c> sentence does. The sentence gives four values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the actions.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps When(string sentence,Action<IScreen,StepValue,StepValue,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,4,false,(screen,v,_)=>step(screen,v[0],v[1],v[2],v[3]));

    /// <summary>Says what a <c>When</c> sentence does for each row of the table below it.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps WhenEachRow(string sentence,Action<IScreen,StepRow> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,0,true,(screen,_,row)=>step(screen,row!));

    /// <summary>Says what a <c>When</c> sentence does for each row of the table below it. The sentence gives one value, which is the same for every row.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps WhenEachRow(string sentence,Action<IScreen,StepRow,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,1,true,(screen,v,row)=>step(screen,row!,v[0]));

    /// <summary>Says what a <c>When</c> sentence does for each row of the table below it. The sentence gives two values, which are the same for every row.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps WhenEachRow(string sentence,Action<IScreen,StepRow,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Act("When",sentence,line,2,true,(screen,v,row)=>step(screen,row!,v[0],v[1]));

    /// <summary>Says what a <c>Then</c> sentence does.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the checks.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Then(string sentence,Action<IAssertions> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,0,false,(screen,_,_)=>step(screen));

    /// <summary>Says what a <c>Then</c> sentence does. The sentence gives one value.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the checks.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Then(string sentence,Action<IAssertions,StepValue> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,1,false,(screen,v,_)=>step(screen,v[0]));

    /// <summary>Says what a <c>Then</c> sentence does. The sentence gives two values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the checks.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Then(string sentence,Action<IAssertions,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,2,false,(screen,v,_)=>step(screen,v[0],v[1]));

    /// <summary>Says what a <c>Then</c> sentence does. The sentence gives three values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the checks.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Then(string sentence,Action<IAssertions,StepValue,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,3,false,(screen,v,_)=>step(screen,v[0],v[1],v[2]));

    /// <summary>Says what a <c>Then</c> sentence does. The sentence gives four values.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword. Write <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</param>
    /// <param name="step">Adds the checks.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps Then(string sentence,Action<IAssertions,StepValue,StepValue,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,4,false,(screen,v,_)=>step(screen,v[0],v[1],v[2],v[3]));

    /// <summary>Says what a <c>Then</c> sentence does for each row of the table below it.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps ThenEachRow(string sentence,Action<IAssertions,StepRow> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,0,true,(screen,_,row)=>step(screen,row!));

    /// <summary>Says what a <c>Then</c> sentence does for each row of the table below it. The sentence gives one value, which is the same for every row.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps ThenEachRow(string sentence,Action<IAssertions,StepRow,StepValue> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,1,true,(screen,v,row)=>step(screen,row!,v[0]));

    /// <summary>Says what a <c>Then</c> sentence does for each row of the table below it. The sentence gives two values, which are the same for every row.</summary>
    /// <param name="sentence">The sentence of the feature file without its keyword.</param>
    /// <param name="step">Runs once for each row. Read a cell with the name of its column.</param>
    /// <param name="line">The compiler fills it in. Messages use it to point to this step.</param>
    /// <returns>This object, so steps can be chained.</returns>
    public FeatureSteps ThenEachRow(string sentence,Action<IAssertions,StepRow,StepValue,StepValue> step,[CallerLineNumber] int line=0)=>
        Check("Then",sentence,line,2,true,(screen,v,row)=>step(screen,row!,v[0],v[1]));
}
