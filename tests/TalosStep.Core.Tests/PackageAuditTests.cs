using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Quality;

namespace TalosStep.Tests;

[TestClass]
public sealed class PackageAuditTests
{
    private const string DeclaredFeed = "https://api.nuget.org/v3/index.json";

    private static string Hash(string text) => Convert.ToBase64String(System.Security.Cryptography.SHA512.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    // ---- Hashes ------------------------------------------------------------------------------

    [TestMethod]
    public void CheckHashes_WhenMetadataAssetsAndLockAgree_Passes()
    {
        string hash = Hash("TalosStep");
        DependencyAudit.CheckHashes(hash, hash, hash);
    }

    [TestMethod]
    public void CheckHashes_WhenAssetsOrLockDisagree_ThrowsInvalidDataException()
    {
        string hash = Hash("TalosStep"), other = Hash("Other");
        Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.CheckHashes(hash, other, hash));
        Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.CheckHashes(hash, hash, other));
        Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.CheckHashes(hash, other, other));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("  ")]
    [DataRow("QQ==")]
    public void CheckHashes_WithEmptyOrShortHash_ThrowsInvalidDataException(string hash) =>
        Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.CheckHashes(hash, hash, hash));

    // ---- Approval ----------------------------------------------------------------------------

    [TestMethod]
    [DataRow("Microsoft")]
    [DataRow("Microsoft Corporation")]
    [DataRow("Microsoft Open Technologies, Inc.")]
    [DataRow("Contoso; Microsoft")]
    public void Check_WithAllowedNameAndMicrosoftAuthor_Passes(string authors) =>
        DependencyAudit.Check("MSTest.Sdk", authors, ["MSTest.Sdk"]);

    [TestMethod]
    public void Check_WithAllowedNameIsCaseInsensitive_Passes() =>
        DependencyAudit.Check("mstest.sdk", "Microsoft", ["MSTest.Sdk"]);

    [TestMethod]
    [DataRow("Sample Vendor")]
    [DataRow("")]
    [DataRow("Microsoft Fakes Ltd")]
    [DataRow("microsoft")]
    public void Check_WithAllowedNameButAnotherAuthor_ThrowsInvalidDataException(string authors) =>
        Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.Check("MSTest.Sdk", authors, ["MSTest.Sdk"]));

    [TestMethod]
    [DataRow("Microsoft.Unknown")]
    [DataRow("MSTest.Sdk.Extra")]
    [DataRow("Microsoft")]
    public void Check_WithANameOutsideTheList_ThrowsEvenForAMicrosoftPrefix(string name)
    {
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.Check(name, "Microsoft", ["MSTest.Sdk"]));
        Assert.AreEqual("Unapproved dependency: " + name, failure.Message);
    }

    // ---- Origin ------------------------------------------------------------------------------

    [TestMethod]
    public void CheckOrigin_WithTheDeclaredFeed_ReturnsTheOrigin() =>
        Assert.AreEqual(DeclaredFeed, DependencyAudit.CheckOrigin(DeclaredFeed, "MSTest.Sdk/4.5.3"));

    [TestMethod]
    [DataRow("https://example.invalid/v3/index.json")]
    [DataRow("http://api.nuget.org/v3/index.json")]
    [DataRow("https://API.NUGET.ORG/v3/index.json")]
    [DataRow("https://api.nuget.org/v3/index.json/")]
    [DataRow("")]
    [DataRow(null)]
    public void CheckOrigin_WithAnUnknownOrMissingSource_ThrowsInvalidDataException(string? origin)
    {
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => DependencyAudit.CheckOrigin(origin, "Sample.Package/1.0.0"));
        Assert.AreEqual("Unexpected origin for Sample.Package/1.0.0", failure.Message);
    }

    // ---- Isolated sample ---------------------------------------------------------------------

    private static DirectoryInfo Sample(string packageSources)
    {
        var root = Directory.CreateTempSubdirectory("TalosStep-audit-");
        Directory.CreateDirectory(Path.Combine(root.FullName, "docs"));
        File.WriteAllText(Path.Combine(root.FullName, "docs", "dependencies.json"), "[\"MSTest.Sdk\"]");
        File.WriteAllText(Path.Combine(root.FullName, "NuGet.Config"),
            "<configuration><packageSources>" + packageSources + "</packageSources></configuration>");
        return root;
    }

    [TestMethod]
    [DataRow("<clear /><add key=\"mirror\" value=\"https://example.invalid/v3/index.json\" />")]
    [DataRow("<clear /><add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" /><add key=\"extra\" value=\"C:\\feed\" />")]
    [DataRow("<clear />")]
    public void Verify_WithAnUnknownPackageSourceInTheSample_FailsBeforeInspectingAnyPackage(string sources)
    {
        var root = Sample(sources);
        try
        {
            var failure = Assert.ThrowsExactly<InvalidDataException>(() =>
                DependencyAudit.Verify(root.FullName, Path.Combine(root.FullName, "dependencies.json")));
            Assert.AreEqual("Unexpected package source.", failure.Message);
            Assert.IsFalse(File.Exists(Path.Combine(root.FullName, "dependencies.json")), "A failed audit writes no receipt.");
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public void Verify_WithTheDeclaredSourceButNoProjects_FailsBecauseThereIsNoInventory()
    {
        var root = Sample("<clear /><add key=\"nuget.org\" value=\"" + DeclaredFeed + "\" />");
        foreach (var folder in new[] { "src", "tools", "tests", "examples" }) Directory.CreateDirectory(Path.Combine(root.FullName, folder));
        try
        {
            var failure = Assert.ThrowsExactly<InvalidDataException>(() =>
                DependencyAudit.Verify(root.FullName, Path.Combine(root.FullName, "dependencies.json")));
            Assert.AreEqual("No package inventory.", failure.Message);
        }
        finally { root.Delete(true); }
    }
}
