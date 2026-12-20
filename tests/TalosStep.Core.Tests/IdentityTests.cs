using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

[assembly: Parallelize(Scope = ExecutionScope.ClassLevel)]
namespace TalosStep.Tests;

[TestClass]
[DoNotParallelize]
public sealed class IdentityTests
{
    // ---- Representation --------------------------------------------------------------------

    [TestMethod]
    public void ToString_WithValidParts_ReturnsRunCaseAndPaddedAttempt()
    {
        Assert.AreEqual("run/XML-001/attempt-01", new AttemptId("run", "XML-001", 1).ToString());
        Assert.AreEqual("run/XML-001/attempt-12", new AttemptId("run", "XML-001", 12).ToString());
        Assert.AreEqual("a/b/attempt-100", new AttemptId("a", "b", 100).ToString());
    }

    [TestMethod]
    [DataRow("pt-BR")]
    [DataRow("fr-FR")]
    [DataRow("ar-SA")]
    [DataRow("en-US")]
    public void ToString_UnderAnyCulture_UsesInvariantAsciiDigits(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            Assert.AreEqual("run/case/attempt-07", new AttemptId("run", "case", 7).ToString());
            Assert.AreEqual("run/case/attempt-2147483647", new AttemptId("run", "case", int.MaxValue).ToString());
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [TestMethod]
    public void Properties_AfterCreation_ReturnTheGivenParts()
    {
        var id = new AttemptId("run-7", "XML-003", 4);
        Assert.AreEqual("run-7", id.RunId);
        Assert.AreEqual("XML-003", id.CaseId);
        Assert.AreEqual(4, id.Number);
    }

    // ---- Equality ----------------------------------------------------------------------------

    [TestMethod]
    public void Equals_WithSameParts_IsTrueAndHashCodesMatch()
    {
        var key = new AttemptId("run", "XML-001", 1);
        var same = new AttemptId("run", "XML-001", 1);
        Assert.AreEqual(key, same);
        Assert.IsTrue(key == same);
        Assert.AreEqual(key.GetHashCode(), same.GetHashCode());
    }

    [TestMethod]
    public void Equals_WithADifferentRunCaseOrNumber_IsFalse()
    {
        var key = new AttemptId("run", "XML-001", 1);
        Assert.AreNotEqual(key, new AttemptId("other", "XML-001", 1));
        Assert.AreNotEqual(key, new AttemptId("run", "XML-002", 1));
        Assert.AreNotEqual(key, new AttemptId("run", "XML-001", 2));
        Assert.IsFalse(key.Equals(null));
    }

    [TestMethod]
    public void GetHashCode_ForEquivalentIdentities_AllowsSetLookup()
    {
        var set = new HashSet<AttemptId> { new("run", "case", 1) };
        Assert.IsTrue(set.Contains(new AttemptId("run", "case", 1)));
        Assert.IsFalse(set.Contains(new AttemptId("run", "case", 2)));
        Assert.IsFalse(set.Add(new AttemptId("run", "case", 1)));
    }

    // ---- Attempt number ---------------------------------------------------------------------

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(int.MinValue)]
    public void Create_WithNonPositiveAttemptNumber_ThrowsArgumentOutOfRangeException(int number)
    {
        var failure = Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new AttemptId("run", "case", number));
        Assert.AreEqual("number", failure.ParamName);
    }

    [TestMethod]
    public void Create_WithTheSmallestPositiveAttemptNumber_Succeeds() =>
        Assert.AreEqual(1, new AttemptId("run", "case", 1).Number);

    // ---- Identifiers -------------------------------------------------------------------------

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("\t")]
    public void Create_WithBlankIdentifier_ThrowsArgumentException(string id)
    {
        Assert.ThrowsExactly<ArgumentException>(() => new AttemptId(id, "case", 1));
        Assert.ThrowsExactly<ArgumentException>(() => new AttemptId("run", id, 1));
    }

    [TestMethod]
    public void Create_WithNullIdentifier_ThrowsArgumentNullException()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new AttemptId(null!, "case", 1));
        Assert.ThrowsExactly<ArgumentNullException>(() => new AttemptId("run", null!, 1));
    }

    [TestMethod]
    [DataRow("..")]
    [DataRow(".")]
    [DataRow("a/b")]
    [DataRow(@"a\b")]
    [DataRow("../x")]
    [DataRow("c:")]
    [DataRow("CON")]
    [DataRow("CON.txt")]
    [DataRow("com1")]
    [DataRow("Lpt9.log")]
    [DataRow("abc.")]
    [DataRow(".hidden")]
    [DataRow("-dash")]
    [DataRow("with space")]
    [DataRow("tab\tinside")]
    [DataRow("cafe\u0301")]
    public void Create_WithUnsafePathCharacters_ThrowsArgumentException(string id)
    {
        var runFailure = Assert.ThrowsExactly<ArgumentException>(() => new AttemptId(id, "case", 1));
        Assert.AreEqual("value", runFailure.ParamName);
        Assert.ThrowsExactly<ArgumentException>(() => new AttemptId("run", id, 1));
    }

    [TestMethod]
    [DataRow("a")]
    [DataRow("0")]
    [DataRow("XML-001")]
    [DataRow("run.1_final-2")]
    [DataRow("COM10")]
    [DataRow("console")]
    public void Create_WithSafeIdentifier_Succeeds(string id) =>
        Assert.AreEqual(id, new AttemptId(id, id, 1).RunId);

    [TestMethod]
    public void Create_WithIdentifierLengthAtTheLimit_SucceedsAndOneMoreFails()
    {
        string longest = new('a', 100);
        Assert.AreEqual(100, new AttemptId(longest, longest, 1).CaseId.Length);
        string tooLong = new('a', 101);
        Assert.ThrowsExactly<ArgumentException>(() => new AttemptId(tooLong, "case", 1));
        Assert.ThrowsExactly<ArgumentException>(() => new AttemptId("run", tooLong, 1));
    }

    [TestMethod]
    public void Create_WithATrailingNewline_ThrowsArgumentException() =>
        Assert.ThrowsExactly<ArgumentException>(() => new AttemptId("run\n", "case", 1));

    [TestMethod]
    public void Validate_WithASafeValue_ReturnsItUnchanged() =>
        Assert.AreEqual("XML-001", AttemptId.Validate("XML-001"));
}
