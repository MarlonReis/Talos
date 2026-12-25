using TalosStep.Quality;

// "coverage <run> portable" proves only the modules the portable suite tests by itself, for a run on a system without the Windows desktop.
bool portable = args.Length == 3 && args[0] == "coverage" && args[2] == "portable";
if (args.Length != 2 && !portable) throw new ArgumentException("Usage: audit|requirements <run-directory> | coverage <run-directory> [portable]");
string root = Directory.GetCurrentDirectory();
string run = Path.GetFullPath(args[1]);
Directory.CreateDirectory(run);
_ = Inventory.Production(root);
if (args[0] == "audit")
{
    DependencyAudit.Verify(root, Path.Combine(run,"dependencies.json"));
    return 0;
}
if (args[0] == "requirements")
{
    CoverageGate.AttachRequirements(run);
    return 0;
}
if (args[0] == "coverage")
{
    BinaryProof.VerifyLoaded(root,run,portable);
    foreach (var group in portable ? new[] {"Core"} : new[] {"Core", "Windows"})
        if (!File.Exists(Path.Combine(run, group, group + ".coverage.xml")))
            throw new InvalidDataException("Missing coverage report for " + group);
}
return args[0] == "coverage" && CoverageGate.Analyze(root, run, portable) ? 0 : 1;
