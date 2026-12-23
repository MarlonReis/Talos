using TalosStep.Quality;

// "modules" is the coverage gate of a folder with its own manifest, such as ide/. The other commands always use the folder they start in.
if (args is ["modules", var output, "--root", var folder, "--manifest", var manifest])
{
    bool complete = ModuleGate.Analyze(Path.GetFullPath(folder), Path.GetFullPath(manifest), Path.GetFullPath(output));
    Console.WriteLine(File.ReadAllText(Path.Combine(Path.GetFullPath(output), "module-coverage.json")));
    return complete ? 0 : 1;
}
if (args is ["vsix", var package, "--root", var extension])
{
    var problems = VsixAudit.Check(Path.GetFullPath(package), Path.GetFullPath(extension));
    foreach (string problem in problems) Console.Error.WriteLine(problem);
    if (problems.Count == 0) Console.WriteLine("The package is as expected.");
    return problems.Count == 0 ? 0 : 1;
}
if (args is ["source-id", .. var folders] && folders.Length > 0)
{
    Console.WriteLine(ReleaseGate.SourceId(folders));
    return 0;
}
// The rehearsal lists the same reasons, but only the publishing mode fails because of them.
if (args is ["release", "rehearsal" or "publish", var checks, "--source", var source])
{
    var reasons = ReleaseGate.Blockers(Path.GetFullPath(checks), source);
    Console.WriteLine(reasons.Count == 0 ? "Every check passed for these sources." : "Publishing is blocked:");
    foreach (string reason in reasons) Console.WriteLine("- " + reason);
    return args[1] == "publish" && reasons.Count > 0 ? 1 : 0;
}
// "coverage <run> portable" proves only the modules the portable suite tests by itself, for a run on a system without the Windows desktop.
bool portable = args.Length == 3 && args[0] == "coverage" && args[2] == "portable";
if (args.Length != 2 && !portable) throw new ArgumentException("Usage: audit|requirements <run-directory> | coverage <run-directory> [portable] | modules <run-directory> --root <folder> --manifest <file> | vsix <package> --root <folder> | source-id <folder>... | release rehearsal|publish <checks.json> --source <id>");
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
