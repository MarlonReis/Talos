using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Quality;

namespace TalosStep.Tests;

[TestClass]
public sealed class ReportTests
{
    [TestMethod]
    [DataRow("yes",true,true)]
    [DataRow("partial",true,false)]
    [DataRow("no",true,false)]
    [DataRow("yes",false,false)]
    public void CoverageRequiresBothOutcomesAndEverySourceRange(string state,bool both,bool accepted)
    {
        var folder=Directory.CreateTempSubdirectory("TalosStep-coverage-");
        string root=folder.FullName;
        try
        {
            foreach(var dir in new[]{"src","tests","tools","examples"}) Directory.CreateDirectory(Path.Combine(root,dir));
            File.WriteAllText(Path.Combine(root,"src","Sample.csproj"),"<Project />");
            File.WriteAllText(Path.Combine(root,"production.json"),"{\"Sample\":\"production\"}");
            File.WriteAllText(Path.Combine(root,"run.started"),"start");
            Assert.ThrowsExactly<InvalidDataException>(()=>CoverageGate.Analyze(root,root));
            string xml=$"""
                <results>
                  <module name="Sample.dll" id="demo">
                    <source_files><source_file id="1" path="Sample.cs" /></source_files>
                    <functions>
                      <function name="Validate" blocks_covered="2" blocks_not_covered="0">
                        <ranges><range source_id="1" start_line="12" end_line="12" covered="{state}" /></ranges>
                      </function>
                    </functions>
                  </module>
                </results>
                """;
            File.WriteAllText(Path.Combine(root,"test.coverage.xml"),xml);
            File.WriteAllLines(Path.Combine(root,"Sample.branches"),new[]{"Sample.cs:12:True","Sample.cs:12:False"});
            File.WriteAllText(Path.Combine(root,"Sample.1.hits"),both?"Sample.cs:12:True\nSample.cs:12:False\n":"Sample.cs:12:True\n");
            File.WriteAllText(Path.Combine(root,"Sample.Core.2.hits"),"unrelated:True");
            Assert.AreEqual(accepted,CoverageGate.Analyze(root,root));
            Assert.IsTrue(File.Exists(Path.Combine(root,"coverage-summary.json")));
            File.WriteAllText(Path.Combine(root,"src","New.csproj"),"<Project />");
            Assert.ThrowsExactly<InvalidDataException>(()=>Inventory.Production(root));
        }
        finally {folder.Delete(true);}
    }
}
