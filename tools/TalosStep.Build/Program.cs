using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using System.Text.RegularExpressions;

string root=Environment.CurrentDirectory;
if(!File.Exists("TalosStep.slnx")) throw new InvalidOperationException("Run this tool from the TalosStep root.");
string mode=args.FirstOrDefault()??"test";
if(mode is not ("bootstrap" or "core" or "test" or "trial" or "trial-core" or "quality" or "pack" or "templates" or "release" or "mutation" or "audit" or "all"))
    throw new ArgumentException("Expected bootstrap, core, test, trial, trial-core, quality, pack, templates, mutation, audit, all or release.");
// trial-core is a mutation trial that builds and runs only the portable suite. It never touches a window or a desktop.
bool portableTrial=mode=="trial-core";
// The desktop suite, the lifecycle checks, packaging and the full mutation campaign drive real Windows applications. On Linux and macOS the
// same modes build everything and run, measure and mutate the portable part, and the report says that the desktop part was not run.
bool desktop=OperatingSystem.IsWindows();
bool trial=mode=="trial" || portableTrial;
string run=Directory.CreateDirectory(trial ? args[1] : Path.Combine(root,"artifacts",DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff",
    System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")[..6])).FullName;
Environment.SetEnvironmentVariable("TALOSSTEP_ROOT",root);
Environment.SetEnvironmentVariable("TALOSSTEP_RUN_REPORT",run);
Environment.SetEnvironmentVariable("TALOSSTEP_EVIDENCE_DIRECTORY",Path.Combine(run,"evidence"));
var failures=new List<string>();
bool lifecycleRan=false, emptyFilter=false, categoriesChecked=false, acceptedRequirements=false;
bool restored=false,compiled=false,tests=false,coverage=false,mutation=false,packed=false,audited=false;
string config="Release";
var manifest=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes("production.json"))!;
var modules=manifest.Where(m=>m.Value=="production").Select(m=>m.Key).ToList();
// Packages without an assembly. They are packed and published with the libraries.
var templates=manifest.Where(m=>m.Value=="template").Select(m=>m.Key).ToList();
var revision=Environment.GetEnvironmentVariable("BUILD_SOURCEVERSION")??"local";
string tools=Path.Combine(root,"tools");
string quality=Dll("Quality"),mutator=Dll("Mutation");
string? category=!trial && mode=="test" && args.Length>1 ? args[1] : null;
File.WriteAllText(Path.Combine(run,"run.started"),DateTimeOffset.UtcNow.ToString("O"));
Console.WriteLine("Run directory: "+run);
int exit=1;
try {exit=await MainAsync();}
catch(Exception failure){Fail(failure.Message);exit=1;}
finally
{
    if(!trial)
    {
        try
        {
            acceptedRequirements=Acceptance.Write(run,revision,lifecycleRan,emptyFilter,categoriesChecked,packed);
            // The requirement fraction is only known now. Attach it to the coverage summary without changing the code verdict.
            if(File.Exists(Path.Combine(run,"coverage-summary.json")) && await Dotnet([quality,"requirements",run],"requirements-fraction")!=0)
                Fail("The requirement fraction could not be attached to the coverage summary.");
            if(mode=="release" && !acceptedRequirements)
            {
                Fail("Missing acceptance evidence or review.");
                exit=1;
            }
        }
        catch(Exception ex) { Fail(ex.Message);exit=1; }
    }
    var files=Directory.EnumerateFiles(run,"*",SearchOption.AllDirectories)
        .Select(f=>Path.GetRelativePath(run,f).Replace('\\','/'))
        .Where(f=>f.EndsWith(".trx",StringComparison.Ordinal) || f.EndsWith("test-counts.json",StringComparison.Ordinal) ||
            f is "coverage-summary.json" or "mutation-summary.json" or "requirements.json" or "dependencies.json" or "binary-proof.json" or "sdk.log")
        .Where(f=>!f.StartsWith("trials/",StringComparison.Ordinal)).Order().ToArray();
    var requirements=File.ReadLines("docs/acceptance.md").Where(r=>Regex.IsMatch(r,@"^\| T\d"))
        .Select(r=>r.Split('|',StringSplitOptions.TrimEntries))
        .Select(fields=>new { id=fields[1],state=fields[4] }).ToArray();
    var evidence=new Dictionary<string,JsonElement>();
    foreach(var filename in files.Where(f=>f.EndsWith("test-counts.json",StringComparison.Ordinal) || f=="coverage-summary.json"))
    {
        try {evidence.Add(filename,JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(run,filename))));}
        catch(JsonException) {Fail("Unreadable report: "+filename);exit=1;}
    }
    bool accepted=mode=="release" && failures.Count==0 && audited && compiled && tests && coverage && mutation && packed && acceptedRequirements;
    var status=accepted ? "Passed" : exit!=0 ? "Failed" : "Pending";
    var report=new { status, mode,revision,os=Environment.OSVersion.ToString(),architecture=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
        desktopSuite=desktop ? "run" : "not run: needs Windows", config, modules, restored,compiled,audited,tests,coverage,mutation,packed,acceptedRequirements,emptyFilter,categoriesChecked,failures, run,files,requirements,evidence };
    File.WriteAllText(Path.Combine(run,"release-check.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions {WriteIndented=true}));
    File.WriteAllText(Path.Combine(run,"summary.md"),$"# TalosStep {mode}\n\nRelease status: {status}\n\nRevision: {revision}\n\n"+
        string.Join("\n",failures.Select(x=>"- "+x))+
        "\n\n## Evidence\n\n"+string.Join("\n",files.Select(f=>"- "+f))+
        "\n\n## Requirements\n\n"+string.Join("\n",requirements.Select(r=>"- "+r.id+" "+r.state))+
        "\n\n"+File.ReadAllText("docs/architecture.md"));
}
return exit;

string Dll(string tool)=>Path.Combine(tools,"TalosStep."+tool,"bin","Release","net10.0","TalosStep."+tool+".dll");
void Fail(string reason){failures.Add(reason);Console.Error.WriteLine(reason);}

async Task<int> MainAsync()
{
    string target=mode=="core" || portableTrial?"tests/TalosStep.Core.Tests/TalosStep.Core.Tests.csproj":"TalosStep.slnx";
    bool bootstrap=mode=="bootstrap";
    if(!trial) await Dotnet(["--info"],"sdk");
    if(!desktop && (mode is "trial" or "pack" or "all" or "release" || category!=null))
    {
        Fail("The "+(category!=null ? "category filter" : mode+" mode")+" needs an interactive Windows agent. On this system use test, quality or mutation portable.");
        return 1;
    }
    // Windows projects still compile here, against the official targeting packs, so a change that breaks them is seen on every system.
    if(!desktop) Environment.SetEnvironmentVariable("EnableWindowsTargeting","true");
    string[] restore=bootstrap ? ["restore",target,"--use-lock-file","--force-evaluate"] : ["restore",target,"--locked-mode"];
    if((mode=="core" || portableTrial) && !File.Exists("tests/TalosStep.Core.Tests/packages.lock.json"))
        restore=["restore",target,"--use-lock-file"];
    restored=await Dotnet(restore,"restore")==0;
    if(!restored){Fail("Restore failed. Run bootstrap for a new source checkout, then review the generated locks.");return 1;}
    if(bootstrap && await Dotnet(["restore",target,"--locked-mode"],"locked-restore")!=0)
    {Fail("Locked restore failed.");return 1;}
    compiled=await Dotnet(["build",target,"-c",config,"--no-restore"],"compile")==0;
    if(compiled && (mode=="core" || portableTrial))
    {
        // The portable suite also checks the mutation catalog of every production module, and that needs each module built. Nothing built here runs.
        const string production="src/TalosStep.Windows/TalosStep.Windows.csproj";
        compiled=await Dotnet(["restore",production,"--locked-mode"],"restore-production")==0 &&
            await Dotnet(["build",production,"-c",config,"--no-restore"],"compile-production")==0;
    }
    if(!compiled){Fail("Build failed.");return 3;}
    if(mode=="core") {tests=await SuiteAsync("Core",false);return tests?0:1;}
    if(portableTrial)
    {
        bool baseline=Environment.GetEnvironmentVariable("TALOSSTEP_BASELINE_COVERAGE")=="1";
        tests=await SuiteAsync("Core",baseline);
        return tests?0:1;
    }
    if(!trial)
    {
        audited=await Dotnet([quality,"audit",run],"audit")==0;
        if(!audited) Fail("Dependency audit failed. Review every package and publisher.");
        if(mode is "bootstrap" or "audit") return audited?0:1;
        if(!audited) return 1;
    }
    if(mode=="pack")
    {
        packed=await PackageAsync();
        if(!packed) Fail("Local package or consumer validation failed.");
        return packed?0:1;
    }
    if(mode=="templates")
    {
        // The desktop is not needed: every combination of the template options is compiled, and only listing the cases needs Windows.
        var feed=await PackAsync();
        bool created=feed!=null && await TemplatesAsync(feed);
        if(!created) Fail("The project template failed.");
        return created?0:1;
    }
    if(mode=="mutation") {mutation=await MutateAsync();return mutation?0:1;}
    bool measure=mode is "quality" or "release" or "all";
    if(measure && desktop)
    {
        (emptyFilter,categoriesChecked)=await VerifySelectionAsync();
        if(!emptyFilter || !categoriesChecked) Fail("Empty selection or filtered discovery failed.");
    }
    bool collect=measure || (trial && Environment.GetEnvironmentVariable("TALOSSTEP_BASELINE_COVERAGE")=="1");
    var portable=category!=null || await SuiteAsync("Core",collect);
    var windows=!desktop || await SuiteAsync("Windows",collect);
    var standalone=new List<string>{"run","--project","tests/TalosStep.Lifecycle.Checks","-c",config,"--no-build"};
    if(Environment.GetEnvironmentVariable("TALOSSTEP_BASH") is {Length:>0} bash)
        standalone.AddRange(["--","--bash",bash]);
    bool lifecycle=trial || category!=null || !desktop || await Dotnet(standalone.ToArray(),"lifecycle")==0;
    lifecycleRan=desktop && !trial && category==null && lifecycle;
    tests=portable && windows && lifecycle;
    if(!tests) {Fail("Test suite failed.");return 1;}
    if(!measure) return 0;
    var probeDir=Path.Combine(run,"probe-run");
    var probes=await Dotnet(desktop ? [mutator,"probes",probeDir] : [mutator,"probes",probeDir,"--scope","portable"],"probes")==0;
    if(probes)
    {
        foreach(var path in Directory.GetFiles(probeDir).Where(x=>x.EndsWith(".hits",StringComparison.Ordinal) || x.EndsWith(".branches",StringComparison.Ordinal)))
            File.Copy(path,Path.Combine(run,Path.GetFileName(path)));
    }
    coverage=await Dotnet(desktop ? [quality,"coverage",run] : [quality,"coverage",run,"portable"],"coverage")==0 && probes;
    if(!coverage) Fail("Coverage is incomplete.");
    if(mode is "all" or "release")
    {
        // These packages are isolated local test inputs. Only release can approve a build.
        packed=await PackageAsync();
        if(!packed) Fail("Local package or consumer validation failed.");
        mutation=await MutateAsync();
        if(!mutation) Fail("Mutation campaign incomplete.");
        bool docs=ValidateDocumentation();
        if(!docs) Fail("Documentation, language or revision review is incomplete.");
    }
    return failures.Count==0 ? 0 : 1;
}

bool ValidateDocumentation()
{
    var readme=File.ReadAllText("README.md");
    bool docs=File.Exists("docs/assets/talosstep-logo.png") && readme.Contains("docs/assets/talosstep-logo.png",StringComparison.Ordinal)
        && Enumerable.Range(1,8).All(n=>readme.Contains($"### UC{n:D2}.",StringComparison.Ordinal))
        && Regex.Matches(readme,@"\]\(#([a-z0-9-]+)\)").All(m=>readme.Contains("id=\""+m.Groups[1].Value+"\"",StringComparison.Ordinal));
    var forbidden=Directory.GetFiles("src","*.cs",SearchOption.AllDirectories)
        .Where(p=>!p.Split(Path.DirectorySeparatorChar).Contains("obj"))
        .Where(p=>Regex.IsMatch(File.ReadAllText(p),@"\b(Janela|Executar|aplicacao|Evidencias|Capturar|Validar|Configurar|Erro|Falha|arquivo)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)).ToArray();
    File.WriteAllText(Path.Combine(run,"language-review.json"),JsonSerializer.Serialize(forbidden));
    return docs && forbidden.Length==0 &&
        (mode!="release" || (Environment.GetEnvironmentVariable("TALOSSTEP_REVIEWED_REVISION")==revision && revision!="local"));
}

async Task<(bool EmptyRejected,bool FiltersVerified)> VerifySelectionAsync()
{
    string[] prefix=["run","--project","tests/TalosStep.Windows.Tests","-c",config,"--no-build","--"];
    string emptyGroup="Empty"+Guid.NewGuid().ToString("N");
    string emptyDirectory=Directory.CreateDirectory(Path.Combine(run,"selection")).FullName;
    int empty=await Dotnet([..prefix,"--results-directory",emptyDirectory,"--filter","TestCategory="+emptyGroup],"empty-selection");
    async Task<bool> Discover(string tag,string[] expected)
    {
        string record="discover-"+tag;
        int result=await Dotnet([..prefix,"--list-tests","--filter","TestCategory="+tag],record);
        string log=File.ReadAllText(Path.Combine(run,record+".log"));
        var discovered=Regex.Matches(log,@"Case_(XML_\d{3})").Select(m=>m.Groups[1].Value).ToArray();
        return result==0 && discovered.Length==expected.Length && discovered.ToHashSet().SetEquals(expected);
    }
    var positive=await Discover("Smoke",["XML_001"]);
    var negative=await Discover("Negative",["XML_002","XML_003","XML_004","XML_005"]);
    File.WriteAllText(Path.Combine(run,"selection.json"),JsonSerializer.Serialize(new {emptyExitCode=empty,positive,negative}));
    return (empty==8,positive && negative);
}

async Task<bool> SuiteAsync(string group,bool measure)
{
    var project="tests/TalosStep."+group+".Tests";
    string directory=Directory.CreateDirectory(Path.Combine(run,group)).FullName;
    string[] prefix=["run","--project",project,"-c",config,"--no-build","--"];
    if(!trial)
    {
        if(await Dotnet([..prefix,"--help"],group+"-help")!=0) return false;
        var help=File.ReadAllText(Path.Combine(run,group+"-help.log"));
        if(!help.Contains("--report-trx",StringComparison.Ordinal) || (measure && !help.Contains("--coverage",StringComparison.Ordinal)))
        {Fail(group+": required MTP extension is missing.");return false;}
    }
    List<string> parameters=[..prefix,"--results-directory",directory,"--report-trx","--report-trx-filename",group+".trx"];
    if(category!=null)
    {
        if(!Regex.IsMatch(category,@"^[A-Za-z0-9_-]+$")) throw new ArgumentException("Invalid category.");
        parameters.AddRange(["--filter","TestCategory="+category]);
    }
    if(measure) parameters.AddRange(["--coverage","--coverage-output-format","xml","--coverage-output",group+".coverage.xml"]);
    int code=await Dotnet(parameters.ToArray(),group);
    string report=Path.Combine(directory,group+".trx");
    if(!File.Exists(report)){Fail(group+": TRX is missing.");return false;}
    var nodes=XDocument.Load(report).Descendants().Where(n=>n.Name.LocalName=="UnitTestResult").ToArray();
    using var inventory=JsonDocument.Parse(File.ReadAllBytes("docs/test-inventory.json"));
    var counts=inventory.RootElement;
    int expected=category==null ? counts.GetProperty(group).GetInt32()
        : counts.GetProperty("categories").TryGetProperty(category,out var count) ? count.GetInt32() : -1;
    var actual=nodes.Length;
    var successful=nodes.Count(n=>(string?)n.Attribute("outcome")=="Passed");
    File.WriteAllText(Path.Combine(directory,"test-counts.json"),JsonSerializer.Serialize(
        new {group,category,expected,actual,successful,exitCode=code}));
    var ok=code==0 && nodes.Length>0 && nodes.All(n=>(string?)n.Attribute("outcome")=="Passed")
        && (expected<0 || nodes.Length==expected);
    if(group=="Windows" && category==null)
        ok &= nodes.Count(n=>((string?)n.Attribute("testName"))?.Contains("_XML_",StringComparison.Ordinal)==true)==5;
    if(!ok) Fail(group+": missing, skipped, failed or unexpected results.");
    return ok;
}

async Task<bool> MutateAsync()
{
    // "mutation portable" mutates the portable modules and runs only the portable suite, so it needs no desktop.
    // The default scope covers every module and runs the desktop suite, which requires an isolated agent.
    var extra=mode=="mutation" ? args.Skip(1).ToList() : [];
    string scope=extra.FirstOrDefault(a=>a is "portable" or "full") ?? "full";
    extra.Remove(scope);
    if(scope=="full" && !desktop)
    {
        Fail("The full mutation campaign runs the desktop suite and needs Windows. On this system use mutation portable.");
        return false;
    }
    if(scope=="full" && Environment.GetEnvironmentVariable("TALOSSTEP_ISOLATED_AGENT")!="1")
    {
        Fail("Mutation requires an explicitly isolated Windows test agent.");
        return false;
    }
    var parameters=new List<string>{mutator,"campaign",run};
    parameters.AddRange(extra);
    parameters.AddRange(["--scope",scope]);
    return await Dotnet(parameters.ToArray(),"mutate")==0;
}

async Task<string?> PackAsync()
{
    var feed=Directory.CreateDirectory(Path.Combine(run,"feed")).FullName;
    foreach(string name in modules.Concat(templates))
    {
        if(await Dotnet(["pack","src/"+name,"-c",config,"--no-restore","--no-build","-o",feed],"pack-"+name)!=0) return null;
    }
    return feed;
}

async Task<bool> PackageAsync()
{
    var feed=await PackAsync();
    if(feed==null) return false;
    foreach(string file in Directory.GetFiles(feed,"*.nupkg"))
    {
        using var zip=ZipFile.OpenRead(file);
        var spec=zip.Entries.Single(e=>e.Name.EndsWith(".nuspec",StringComparison.OrdinalIgnoreCase));
        using var specStream=spec.Open();
        var metadata=XDocument.Load(specStream).Descendants().Single(x=>x.Name.LocalName=="metadata");
        var name=metadata.Elements().Single(x=>x.Name.LocalName=="id").Value;
        bool template=templates.Contains(name);
        if(!template && (!modules.Contains(name) || !zip.Entries.Any(e=>e.Name==name+".dll") || !zip.Entries.Any(e=>e.Name==name+".xml"))) return false;
        // Only the MSTest adapter may bring the test framework. Every other package depends on TalosStep packages alone.
        if(metadata.Descendants().Where(x=>x.Name.LocalName=="dependency").Select(x=>(string?)x.Attribute("id")??"")
            .Any(id=>template || !modules.Contains(id) && !(name=="TalosStep.MSTest" && id=="MSTest.TestFramework"))) return false;
        if(name=="TalosStep.MSTest" && (zip.GetEntry("buildTransitive/TalosStep.MSTest.targets")==null ||
            zip.GetEntry("tools/net10.0/TalosStep.Generator.dll")==null || zip.GetEntry("tools/net10.0/TalosStep.Gherkin.dll")==null)) return false;
        if(metadata.Elements().SingleOrDefault(x=>x.Name.LocalName=="readme")?.Value!="README.md" ||
            metadata.Elements().SingleOrDefault(x=>x.Name.LocalName=="icon")?.Value!="icon.png") return false;
        foreach(var (entryName,source) in new[]{("README.md",$"docs/nuget/{name}.md"),("icon.png","docs/assets/icon.png"),
            ("docs/assets/talosstep-logo.png","docs/assets/talosstep-logo.png")})
        {
            var entry=zip.GetEntry(entryName);
            if(entry==null) return false;
            using var input=entry.Open();
            if(!System.Security.Cryptography.SHA256.HashData(input)
                .SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source)))) return false;
        }
        if(zip.Entries.Any(e=>e.Name.EndsWith(".vsix",StringComparison.OrdinalIgnoreCase) ||
            (e.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) && !modules.Contains(Path.GetFileNameWithoutExtension(e.Name)) &&
                !(name=="TalosStep.MSTest" && e.FullName=="tools/net10.0/TalosStep.Generator.dll")))) return false;
    }
    if(Directory.GetFiles(feed,"*.nupkg").Length!=modules.Count+templates.Count) return false;
    var packages=Directory.GetFiles(feed,"*.nupkg").ToDictionary(x=>Path.GetFileName(x),
        x=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(x))));
    File.WriteAllText(Path.Combine(run,"local-packages.json"),JsonSerializer.Serialize(packages));
    string consumer=Directory.CreateDirectory(Path.Combine(run,"clean-consumer")).FullName;
    File.Copy("examples/TalosStep.Consumer/Program.cs",Path.Combine(consumer,"Program.cs"));
    File.Copy("examples/TalosStep.Consumer/TalosStep.Consumer.csproj",Path.Combine(consumer,"Consumer.csproj"));
    string demo=Path.Combine(root,"examples/TalosStep.PayrollDemo/bin/Release/net10.0-windows10.0.19041.0/PayrollDemo.exe");
    string project=Path.Combine(consumer,"Consumer.csproj");
    // Override implicit parent props so the consumer has its own project identity and no project references.
    string version=XDocument.Load("Directory.Build.props").Descendants("Version").Single().Value;
    new XDocument(new XElement("Project",new XElement("PropertyGroup",new XElement("Version",version),
        new XElement("PackageSmoke","true"),new XElement("ImplicitUsings","enable"),new XElement("Nullable","enable"))))
        .Save(Path.Combine(consumer,"Directory.Build.props"));
    File.WriteAllText(Path.Combine(consumer,"Directory.Build.targets"),"<Project />");
    WriteFeedConfig(feed,consumer);
    if(await Dotnet(["restore",project,"-p:PackageSmoke=true","--packages",Path.Combine(run,"packages")],"restore-consumer")!=0) return false;
    using var assets=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(consumer,"obj","project.assets.json")));
    var libraries=assets.RootElement.GetProperty("libraries").EnumerateObject().ToArray();
    if(libraries.Any(x=>x.Value.GetProperty("type").GetString()=="project") ||
        modules.Any(m=>m!="TalosStep.MSTest" && !libraries.Any(x=>x.Name==m+"/"+version))) return false;
    packed=await Dotnet(["run","--project",project,"-p:PackageSmoke=true","-c",config,"--no-restore","--",demo],"consumer")==0;
    if(packed)
    {
        var output=File.ReadAllText(Path.Combine(run,"consumer.log"));
        packed=output.Contains("/valid/attempt-01 Passed",StringComparison.Ordinal) &&
            output.Contains("/invalid/attempt-01 Passed",StringComparison.Ordinal);
    }
    return packed && await TemplatesAsync(feed);
}

// The Windows SDK targeting pack and MSTest are official Microsoft packages from NuGet.org. TalosStep packages must come only
// from the local feed, so package source mapping pins them there and keeps a public look-alike from winning.
void WriteFeedConfig(string feed,string folder)=>
    new XDocument(new XElement("configuration",
        new XElement("packageSources",new XElement("clear"),
            new XElement("add",new XAttribute("key","local-feed"),new XAttribute("value",feed)),
            new XElement("add",new XAttribute("key","nuget.org"),new XAttribute("value","https://api.nuget.org/v3/index.json"),
                new XAttribute("protocolVersion","3"))),
        new XElement("packageSourceMapping",
            new XElement("packageSource",new XAttribute("key","local-feed"),
                modules.Select(m=>new XElement("package",new XAttribute("pattern",m)))),
            new XElement("packageSource",new XAttribute("key","nuget.org"),
                new XElement("package",new XAttribute("pattern","*"))))))
        .Save(Path.Combine(folder,"NuGet.Config"));

// Creates one project for each combination of the template options, outside the repository tree rules, and compiles all of them in one build.
// On Windows it also lists the cases of the sample feature.
async Task<bool> TemplatesAsync(string feed)
{
    string work=Directory.CreateDirectory(Path.Combine(run,"templates")).FullName;
    string hive=Path.Combine(work,"hive");
    string version=XDocument.Load("Directory.Build.props").Descendants("Version").Single().Value;
    if(await Dotnet(["new","install",Path.Combine(feed,"TalosStep.Templates."+version+".nupkg"),"--debug:custom-hive",hive],"template-install")!=0) return false;
    WriteFeedConfig(feed,work);
    File.WriteAllText(Path.Combine(work,"Directory.Build.props"),"<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>");
    File.WriteAllText(Path.Combine(work,"Directory.Build.targets"),"<Project />");
    string[] options=["screenshotOnFailure","videoOnFailure","sampleFeature","lifecycle"];
    var projects=new List<string>();
    for(int mask=0;mask<1<<options.Length;mask++)
    {
        // The names and values have characters that must be escaped in code, in JSON and in XML.
        string name=$"Talos.My-App {mask:D2}";
        List<string> create=["new","talosstep-uitest","-n",name,"-o",Path.Combine(work,"p"+mask.ToString("D2")),"--debug:custom-hive",hive,"--no-update-check",
            "--application",@"C:\QA & Co\Démo.exe","--windowTitle","A \"title\" <1>"];
        for(int bit=0;bit<options.Length;bit++) create.AddRange(["--"+options[bit],(mask&1<<bit)!=0 ? "true" : "false"]);
        if(await Dotnet([..create],"template-"+mask)!=0) return false;
        string project=Path.Combine(work,"p"+mask.ToString("D2"),name+".csproj");
        using var settings=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(project)!,"talosstep.json")));
        if(settings.RootElement.GetProperty("application").GetString()!=@"C:\QA & Co\Démo.exe" ||
            settings.RootElement.GetProperty("mainWindow").GetString()!="A \"title\" <1>" ||
            settings.RootElement.GetProperty("screenshotOnFailure").GetBoolean()!=((mask&1)!=0) ||
            settings.RootElement.TryGetProperty("video",out _)!=((mask&2)!=0)) return false;
        projects.Add(project);
    }
    string all=Path.Combine(work,"All.slnx");
    new XDocument(new XElement("Solution",projects.Select(p=>new XElement("Project",new XAttribute("Path",Path.GetRelativePath(work,p).Replace('\\','/'))))))
        .Save(all);
    if(await Dotnet(["restore",all,"--packages",Path.Combine(run,"packages")],"template-restore")!=0 ||
        await Dotnet(["build",all,"-c",config,"--no-restore"],"template-build")!=0) return false;
    foreach(string project in projects.Where((_,mask)=>(mask&4)!=0))
    {
        string generated=Directory.GetFiles(Path.Combine(Path.GetDirectoryName(project)!,"obj",config),"TalosStep.FeatureSuites.g.cs",SearchOption.AllDirectories).Single();
        if(Regex.Count(File.ReadAllText(generated),@"\[TestMethod\]")!=2) return false;
    }
    if(!desktop) return true;
    if(await Dotnet(["run","--project",projects[^1],"-c",config,"--no-build","--","--list-tests"],"template-list")!=0) return false;
    string listed=File.ReadAllText(Path.Combine(run,"template-list.log"));
    return listed.Contains("Case_SAMPLE_001",StringComparison.Ordinal) && listed.Contains("Case_SAMPLE_002",StringComparison.Ordinal);
}

async Task<int> Dotnet(string[] arguments,string name)
{
    var start=new ProcessStartInfo("dotnet"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
    foreach(string arg in arguments)start.ArgumentList.Add(arg);
    Console.WriteLine("dotnet "+string.Join(" ",arguments));
    using var process=Process.Start(start)??throw new InvalidOperationException("Unable to start dotnet.");
    var stdout=process.StandardOutput.ReadToEndAsync();
    var stderr=process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    var text=await stdout+Environment.NewLine+await stderr;
    await File.WriteAllTextAsync(Path.Combine(run,name+".log"),text);
    if(process.ExitCode!=0 || name is "Core" or "Windows") Console.WriteLine(text);
    return process.ExitCode;
}
