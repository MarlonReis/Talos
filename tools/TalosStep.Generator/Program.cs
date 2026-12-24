using TalosStep.Gherkin;

// A thin shell around SuiteCommand. The logic lives in the tested production assembly.
Console.OutputEncoding=System.Text.Encoding.UTF8;
return SuiteCommand.Run(args,Console.Out);
