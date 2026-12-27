using System.Drawing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>Checks that a picture reads only the parts of a window that changed, and never shows a part that nobody read.</summary>
[TestClass]
public sealed class CheckedPartsTests
{
    private static readonly Rectangle Window = new(10, 10, 40, 20);
    private static readonly Rectangle Left = new(0, 0, 20, 20);
    private static readonly Rectangle Right = new(20, 0, 20, 20);
    private static readonly Rectangle Secret = new(2, 2, 6, 4);

    /// <summary>A window with two parts. A test changes its colors and what is inside the left part.</summary>
    private sealed class Screen : IWindowTarget, IFrameSource
    {
        public ManualClock Clock { get; } = new();
        public CheckedParts Parts { get; }
        public Color LeftColor { get; set; } = Color.White;
        public Color RightColor { get; set; } = Color.Gray;
        public TimeSpan Took { get; set; }
        public int LeftReads { get; private set; }
        public int RightReads { get; private set; }
        public int Grabs { get; private set; }
        public Action<Screen> OnRead { get; set; } = _ => { };
        public Func<int, IReadOnlyList<Rectangle>> Protected { get; set; } = _ => [Secret];
        public Func<int, WindowSnapshot, WindowSnapshot> OnMeasure { get; set; } = (_, window) => window;
        public string[] Required { get; set; } = [];
        private int _measures;

        public Screen() => Parts = new(Clock);

        public Frame Picture(bool patient = true) => new FrameGrabber(this, this, new BlackoutMasker(), Parts, patient).Grab();

        public WindowSnapshot Measure() => OnMeasure(_measures++, new(Window, [])
        {
            Required = Required,
            Parts =
            [
                new("left", Left, () =>
                {
                    int number = LeftReads++;
                    Clock.Advance(Took);
                    OnRead(this);
                    return new(Protected(number), ["Password"]);
                }),
                new("right", Right, () => { RightReads++; return new([], []); })
            ]
        });

        public Frame Grab(Size size)
        {
            Grabs++;
            var frame = Frame.Solid(size.Width, size.Height, LeftColor);
            for (int y = 0; y < size.Height; y++)
                for (int x = Right.Left; x < size.Width; x++)
                    (frame.Bgra[(y * size.Width + x) * 4], frame.Bgra[(y * size.Width + x) * 4 + 1], frame.Bgra[(y * size.Width + x) * 4 + 2]) = (RightColor.B, RightColor.G, RightColor.R);
            return frame;
        }
    }

    private static bool IsBlack(Frame frame, int x, int y) => frame.Pixel(x, y).ToArgb() == Color.Black.ToArgb();

    [TestMethod]
    public void ASecondPicture_OfTheSameWindow_ReadsNothingAndHidesTheSame()
    {
        var screen = new Screen();
        for (int number = 0; number < 3; number++)
        {
            var frame = screen.Picture();
            Assert.IsTrue(IsBlack(frame, 3, 3));
            Assert.IsFalse(IsBlack(frame, 12, 12));
            Assert.IsFalse(IsBlack(frame, 30, 3));
        }
        Assert.AreEqual(1, screen.LeftReads);
        Assert.AreEqual(1, screen.RightReads);
        Assert.AreEqual(4, screen.Grabs, "Two for the first picture, one for each other.");
    }

    [TestMethod]
    public void APartThatLooksDifferent_IsReadAgainAndTheOtherIsNot()
    {
        var screen = new Screen();
        screen.Picture();
        screen.LeftColor = Color.Yellow;
        screen.Protected = _ => [new(10, 10, 4, 4)];
        var frame = screen.Picture();
        Assert.IsTrue(IsBlack(frame, 11, 11));
        Assert.IsFalse(IsBlack(frame, 3, 3));
        Assert.AreEqual(2, screen.LeftReads);
        Assert.AreEqual(1, screen.RightReads);
    }

    [TestMethod]
    public void APartThatMoved_IsReadAgain()
    {
        var screen = new Screen();
        screen.Picture();
        screen.OnMeasure = (_, window) => window with { Parts = [window.Parts[0] with { Area = Left with { Height = 19 } }, window.Parts[1]] };
        screen.Picture();
        Assert.AreEqual(2, screen.LeftReads);
    }

    [TestMethod]
    public void APartThatChangesWhileItIsRead_IsAcceptedWhenASecondReadingIsTheSame()
    {
        var screen = new Screen { OnRead = window => window.LeftColor = Color.FromArgb(1, window.LeftReads, 1) };
        Assert.IsTrue(IsBlack(screen.Picture(), 3, 3));
        Assert.AreEqual(2, screen.LeftReads);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void APartThatNeverRests_IsRefused(bool sameControls)
    {
        var screen = new Screen { OnRead = window => window.LeftColor = Color.FromArgb(1, window.LeftReads, 1) };
        if (sameControls) screen.OnMeasure = (_, window) => window with { Parts = [window.Parts[0] with { Read = () => { window.Parts[0].Read(); return new([], [Guid.NewGuid().ToString()]); } }] };
        else screen.Protected = number => [Secret with { X = number }];
        var failure = Assert.ThrowsExactly<InfrastructureException>(() => screen.Picture());
        Assert.AreEqual("EvidenceUnavailable: window geometry changed.", failure.Message);
        Assert.AreEqual(4, screen.LeftReads);
    }

    [TestMethod]
    public void APartThatAppearsOrMovesDuringThePicture_GivesNoPicture()
    {
        foreach (Func<WindowSnapshot, WindowSnapshot> change in new Func<WindowSnapshot, WindowSnapshot>[]
        {
            window => window with { Parts = [window.Parts[0]] },
            window => window with { Parts = [window.Parts[0], window.Parts[1] with { Area = Right with { X = 21, Width = 19 } }] },
            window => window with { Parts = [window.Parts[0], window.Parts[1] with { Key = "other" }] }
        })
        {
            var screen = new Screen { OnMeasure = (number, window) => number == 0 ? window : change(window) };
            var failure = Assert.ThrowsExactly<InfrastructureException>(() => screen.Picture());
            Assert.AreEqual("EvidenceUnavailable: window geometry changed.", failure.Message);
        }
    }

    [TestMethod]
    public void AVideo_HidesASlowPartForAWhileInsteadOfReadingItAgain()
    {
        var screen = new Screen { Took = TimeSpan.FromSeconds(20) };
        Assert.IsFalse(IsBlack(screen.Picture(patient: false), 12, 12));
        screen.LeftColor = Color.Yellow;

        var frame = screen.Picture(patient: false);
        Assert.IsTrue(IsBlack(frame, 0, 0) && IsBlack(frame, 19, 19));
        Assert.IsFalse(IsBlack(frame, 20, 0));
        screen.Clock.Advance(TimeSpan.FromSeconds(199.9));
        Assert.IsTrue(IsBlack(screen.Picture(patient: false), 12, 12));
        Assert.AreEqual(1, screen.LeftReads);

        screen.Clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.IsFalse(IsBlack(screen.Picture(patient: false), 12, 12));
        Assert.AreEqual(2, screen.LeftReads);
    }

    [TestMethod]
    public void APictureOfAStep_ReadsASlowPartAtOnce()
    {
        var screen = new Screen { Took = TimeSpan.FromSeconds(20) };
        screen.Picture(patient: false);
        screen.LeftColor = Color.Yellow;
        Assert.IsFalse(IsBlack(screen.Picture(), 12, 12));
        Assert.AreEqual(2, screen.LeftReads);
    }

    [TestMethod]
    [DataRow(999, 2)]
    [DataRow(1000, 1)]
    public void OnlyAPartThatTakesASecondIsSlow(int milliseconds, int reads)
    {
        var screen = new Screen { Took = TimeSpan.FromMilliseconds(milliseconds) };
        screen.Picture(patient: false);
        screen.LeftColor = Color.Yellow;
        screen.Picture(patient: false);
        Assert.AreEqual(reads, screen.LeftReads);
    }

    [TestMethod]
    public void AVideo_NeverReadsASlowPartTwiceInOnePicture()
    {
        var screen = new Screen { Took = TimeSpan.FromSeconds(2), OnRead = window => window.LeftColor = Color.FromArgb(1, window.LeftReads, 1) };
        Assert.IsTrue(IsBlack(screen.Picture(patient: false), 12, 12));
        Assert.AreEqual(1, screen.LeftReads);
    }

    [TestMethod]
    public void ADeclaredControl_MustBeFoundUnlessItsPartIsHidden()
    {
        var screen = new Screen { Required = ["Password"], Took = TimeSpan.FromSeconds(5) };
        Assert.IsTrue(IsBlack(screen.Picture(), 3, 3));

        screen.Required = ["Password", "Other"];
        var failure = Assert.ThrowsExactly<InfrastructureException>(() => screen.Picture());
        Assert.AreEqual("EvidenceUnavailable: protected element missing.", failure.Message);

        screen.OnMeasure = (_, window) => window with { Found = ["Other"] };
        Assert.IsTrue(IsBlack(screen.Picture(), 3, 3));

        screen.OnMeasure = (_, window) => window;
        screen.LeftColor = Color.Yellow;
        Assert.IsTrue(IsBlack(screen.Picture(patient: false), 12, 12), "Nobody sees what is in a hidden part.");
    }

    [TestMethod]
    public void WithoutAMemory_EveryPictureReadsEverything()
    {
        var screen = new Screen();
        new FrameGrabber(screen, screen, new BlackoutMasker()).Grab();
        new FrameGrabber(screen, screen, new BlackoutMasker()).Grab();
        Assert.AreEqual(2, screen.LeftReads);
    }

    [TestMethod]
    public void TheHash_DependsOnThePixelsOfTheRegionOnly()
    {
        var frame = Frame.Solid(4, 4, Color.White);
        string before = CheckedParts.PixelsOf(frame, new(1, 1, 2, 2));
        foreach (int outside in new[] { 0, 3, 4, 7, 8, 11, 12, 15 }) frame.Bgra[outside * 4] = 1;
        Assert.AreEqual(before, CheckedParts.PixelsOf(frame, new(1, 1, 2, 2)));
        foreach (int inside in new[] { 5, 6, 9, 10 })
        {
            frame.Bgra[inside * 4]--;
            Assert.AreNotEqual(before, CheckedParts.PixelsOf(frame, new(1, 1, 2, 2)));
            frame.Bgra[inside * 4]++;
        }
    }
}
