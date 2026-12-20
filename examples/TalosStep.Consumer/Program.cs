using TalosStep;

if (args.Length != 1)
    throw new ArgumentException("Pass the absolute path to PayrollDemo.exe.");

var directory = Directory.CreateTempSubdirectory("talos-consumer-");
try
{
    await Run("valid", "<Demo id=\"1\" />", "Accepted");
    await Run("invalid", "<Other id=\"1\" />", "Rejected");
}
finally
{
    directory.Delete(true);
}

async Task Run(string caseId, string xml, string expected)
{
    var file = Path.Combine(directory.FullName, caseId + ".xml");
    await File.WriteAllTextAsync(file, xml);
    await Talos.Application(args[0]).Window("XML Validator")
        .Fill("#XmlPath", file)
        .Click("#Validate")
        .ShouldDisplay(expected)
        .RunAsync();
    Console.WriteLine($"/{caseId}/attempt-01 Passed");
}
