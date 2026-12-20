using TalosStep.Quality;

if (args.Length != 2) throw new ArgumentException("Usage: audit|coverage|requirements <run-directory>");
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
    BinaryProof.VerifyLoaded(root,run);
    foreach (var group in new[] {"Core", "Windows"})
        if (!File.Exists(Path.Combine(run, group, group + ".coverage.xml")))
            throw new InvalidDataException("Missing coverage report for " + group);
}
return args[0] == "coverage" && CoverageGate.Analyze(root, run) ? 0 : 1;
