using System.IO;
using TalosStep;

if(args.Length!=1) throw new ArgumentException("Pass the absolute path to PayrollDemo.exe.");
var directory=Directory.CreateTempSubdirectory("TalosStep-sample-");
try
{
    var suite=Talos.Configure().Application(args[0]).MainWindow("XML Validator")
        .ReadyWhen("#XmlPath").StepTimeout(TimeSpan.FromSeconds(10)).Build();
    foreach(var entry in new[] { ("valid","<Demo id=\"1\" />","Accepted","XML validated"),
                                  ("invalid","<Demo id=\"\" />","Rejected","Invalid XML") })
    {
        var file=Path.Combine(directory.FullName,entry.Item1+".xml");
        await File.WriteAllTextAsync(file,entry.Item2);
        var result=await suite.Scenario(entry.Item1,"Validate a payroll file")
            .Given("I have selected a document",ui=>ui.Fill("#XmlPath",file))
            .When("I validate the file",ui=>ui.Click("#Validate"))
            .Then("I see the expected status",ui=>ui.ShouldDisplay(entry.Item3))
            .And("I see the expected message",ui=>ui.ShouldDisplay(entry.Item4).ShouldDisplay("Clicks: 1"))
            .RunAsync();
        Console.WriteLine($"{result.Attempt} {result.Status} {result.Manifest}");
    }
}
finally {directory.Delete(true);}
