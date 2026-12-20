using System.IO;
using TalosStep.Core;
using TalosStep.Gherkin;

namespace TalosStep.Integration;

/// <summary>The state of one XML case: the expanded case, the plan being built for it and the private input file.</summary>
internal sealed record XmlContext(ScenarioCase Item,BusinessPlan Plan,string File)
{
    public XmlValidatorPage Page=>new(Plan);
    public StepOrigin Origin(Step step)=>new(step.Phase,step.Text,step.Origin.File,step.Origin.Line,Item.Example?.Line,Item.Origin.Line);

    public void Select(Step step,string contents)
    {
        System.IO.File.WriteAllText(File,contents);
        Plan.Act(Origin(step),ui=>ui.Fill("#XmlPath",File));
    }

    public void See(Step step,string message)=>Plan.Check(Origin(step),ui=>ui.ShouldDisplay(message));

    /// <summary>A negated sentence is bound to a query that proves the text is absent. It is never bound to a missing positive check.</summary>
    public void NotSee(Step step,string message)=>Plan.Check(Origin(step),ui=>ui.ShouldNotDisplay(message));
}

/// <summary>Maps business expectations to the exact labels and messages shown by the PayrollDemo window.</summary>
internal sealed class XmlValidatorPage(BusinessPlan plan)
{
    private static string Status(string value)=>value switch
    {
        "accepted"=>"Accepted",
        "rejected"=>"Rejected",
        _=>throw new FormatException("Unknown expected XML status.")
    };

    private static string Message(string value)=>value switch
    {
        "invalid XML"=>"Invalid XML",
        "XML validated"=>"XML validated",
        "File not found"=>"File not found",
        _=>throw new FormatException("Unknown expected XML message.")
    };

    internal void ExpectStatus(XmlContext context,Step step,string value)=>plan.Check(context.Origin(step),
        ui=>ui.ShouldDisplay(Status(value)));

    internal void ExpectMessage(XmlContext context,Step step,string value)=>plan.Check(context.Origin(step),
        ui=>ui.ShouldDisplay(Message(value)));

    internal void RejectMessage(XmlContext context,Step step,string value)=>plan.Check(context.Origin(step),
        ui=>ui.ShouldNotDisplay(Message(value)));
}

/// <summary>The step definitions of XmlValidation.feature. They add commands to a plan. Nothing runs until the plan runs.</summary>
internal static class XmlStepDefinitions
{
    internal static Bindings<XmlContext> Create()=>new Bindings<XmlContext>()
        .Define("the XML validator is ready",(c,s)=>c.Plan.Check(c.Origin(s),ui=>ui.ShouldBeEnabled("#Validate")))
        .Define("I have a valid XML document",(c,s)=>c.Select(s,"<Demo id=\"1\" />"))
        .Define("I have selected a valid XML file",(c,s)=>c.Select(s,"<Demo id=\"1\" />"))
        .Define("I have the following XML file",(c,s)=>c.Select(s,s.Document?.Text??throw new FormatException("Expected a Doc String.")))
        .Define("the selected file has been deleted",(c,s)=>c.Plan.Arrange(c.Origin(s),ct=>
        {
            ct.ThrowIfCancellationRequested();
            File.Delete(c.File);
            return Task.CompletedTask;
        }))
        .Define("I validate the file",(c,s)=>c.Plan.Act(c.Origin(s),ui=>ui.Click("#Validate")))
        .Define("the document is accepted",(c,s)=>c.Page.ExpectStatus(c,s,"accepted"))
        .Define("I see a success message",(c,s)=>c.Page.ExpectMessage(c,s,"XML validated"))
        .Define("I see a file not found message",(c,s)=>c.Page.ExpectMessage(c,s,"File not found"))
        .Define("I do not see an invalid XML message",(c,s)=>c.Page.RejectMessage(c,s,"invalid XML"))
        .Define("I do not see a success message",(c,s)=>c.Page.RejectMessage(c,s,"XML validated"))
        .Define("I see the following validation result",(c,s)=>
        {
            foreach(var row in s.Table.Skip(1))
                if(row[0]=="status") c.Page.ExpectStatus(c,s,row[1]);
                else if(row[0]=="message") c.Page.ExpectMessage(c,s,row[1]);
                else throw new FormatException("Unknown XML result field.");
        });
}
