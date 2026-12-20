using TalosStep.Gherkin;

// A thin shell around SuiteGenerator. The logic lives in the tested production assembly.
if(args.Length!=2) throw new ArgumentException("Expected a feature directory and an output file.");
SuiteGenerator.WriteIfChanged(args[1],
    SuiteGenerator.Generate(Directory.GetFiles(args[0],"*.feature"),"TalosStep.Integration","FeatureSuite"));
