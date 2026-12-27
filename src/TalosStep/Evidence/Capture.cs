using System.Drawing;
using System.Security.Cryptography;

namespace TalosStep;

/// <summary>Raw pixels of one window, four bytes per pixel in B, G, R, A order. Alpha is always opaque.</summary>
internal sealed class Frame
{
    /// <summary>Creates a frame from its pixels. The array is not copied.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="bgra">The pixels, row by row, with exactly four bytes for each one.</param>
    /// <exception cref="InvalidOperationException">The size is not positive or does not match the number of bytes.</exception>
    internal Frame(int width,int height,byte[] bgra)
    {
        if(width<1 || height<1 || (long)width*height*4!=bgra.Length) throw new InvalidOperationException("EvidenceUnavailable: invalid frame.");
        Width=width;
        Height=height;
        Bgra=bgra;
    }

    /// <summary>The width in pixels.</summary>
    internal int Width {get;}

    /// <summary>The height in pixels.</summary>
    internal int Height {get;}

    /// <summary>The pixels. A masker changes them in place.</summary>
    internal byte[] Bgra {get;}

    /// <summary>Creates a frame of one color. Tests use it in place of a real window.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="color">The color of every pixel. Its alpha is ignored.</param>
    /// <returns>The frame.</returns>
    internal static Frame Solid(int width,int height,Color color)
    {
        var bytes=new byte[checked(width*height*4)];
        for(int i=0;i<bytes.Length;i+=4) (bytes[i],bytes[i+1],bytes[i+2],bytes[i+3])=(color.B,color.G,color.R,255);
        return new(width,height,bytes);
    }

    /// <summary>Reads one pixel.</summary>
    /// <param name="x">The column, starting at 0.</param>
    /// <param name="y">The row, starting at 0.</param>
    /// <returns>The color of the pixel.</returns>
    internal Color Pixel(int x,int y)
    {
        int at=(y*Width+x)*4;
        return Color.FromArgb(Bgra[at+3],Bgra[at+2],Bgra[at+1],Bgra[at]);
    }
}

/// <summary>Where a window is on the screen and which parts of it are protected, in window coordinates.</summary>
/// <param name="Area">The position and size of the window on the screen.</param>
/// <param name="Protected">The regions to hide, measured from the top left corner of the window.</param>
internal sealed record WindowSnapshot(Rectangle Area,IReadOnlyList<Rectangle> Protected)
{
    /// <summary>The parts that were not read yet. Reading one can take many seconds.</summary>
    internal IReadOnlyList<WindowPart> Parts {get;init;}=[];
    /// <summary>The declared controls that were found outside the parts.</summary>
    internal IReadOnlyList<string> Found {get;init;}=[];
    /// <summary>The declared controls that must be found, because they must be hidden.</summary>
    internal IReadOnlyList<string> Required {get;init;}=[];
}

/// <summary>What is inside a part of a window.</summary>
/// <param name="Protected">The regions to hide, in window coordinates.</param>
/// <param name="Found">The declared controls that it contains.</param>
internal sealed record PartContent(IReadOnlyList<Rectangle> Protected,IReadOnlyList<string> Found)
{
    /// <summary>Compares two readings of a part.</summary>
    /// <param name="other">The other reading.</param>
    /// <returns>True when the same regions are hidden for the same controls.</returns>
    internal bool Matches(PartContent other)=>Protected.SequenceEqual(other.Protected) && Found.SequenceEqual(other.Found);
}

/// <summary>A part of a window that nothing inside it can leave, because Windows cuts its content at the edge.</summary>
/// <param name="Key">The identity of the part while it exists.</param>
/// <param name="Area">Its visible region, in window coordinates.</param>
/// <param name="Read">Reads what is inside it now.</param>
internal sealed record WindowPart(string Key,Rectangle Area,Func<PartContent> Read);

/// <summary>
/// Remembers what was found inside the parts of a window. A part that looks exactly as it did when it was read needs no new reading, because the
/// same pixels were already judged. Only a hash of the pixels is kept, and only in memory.
/// </summary>
/// <param name="clock">The source of time.</param>
internal sealed class CheckedParts(TimeProvider clock)
{
    /// <summary>A part that takes at least this long to read is slow.</summary>
    private static readonly TimeSpan _slow=TimeSpan.FromSeconds(1);
    /// <summary>A slow part is read again only after this many times the duration of its last reading.</summary>
    private const int Rest=10;
    /// <summary>The parts by their identity.</summary>
    private readonly Dictionary<string,(Rectangle Area,string Pixels,PartContent Content)> _known=new(StringComparer.Ordinal);
    /// <summary>When each part was read last and how long it took.</summary>
    private readonly Dictionary<string,(long At,TimeSpan Took)> _readings=new(StringComparer.Ordinal);

    /// <summary>Finds what is inside a part that looks as it did when it was read.</summary>
    /// <param name="part">The part.</param>
    /// <param name="frame">The pixels of the window.</param>
    /// <returns>The content, or null when the part must be read.</returns>
    internal PartContent? Find(WindowPart part,Frame frame) =>
        _known.TryGetValue(part.Key,out var known) && known.Area==part.Area && known.Pixels==PixelsOf(frame,part.Area) ? known.Content : null;

    /// <summary>Reads a part and measures how long that takes.</summary>
    /// <param name="part">The part.</param>
    /// <returns>Its content.</returns>
    internal PartContent Read(WindowPart part)
    {
        long start=clock.GetTimestamp();
        var content=part.Read();
        _readings[part.Key]=(clock.GetTimestamp(),clock.GetElapsedTime(start));
        return content;
    }

    /// <summary>Tells whether a slow part was read a short time ago.</summary>
    /// <param name="part">The part.</param>
    /// <returns>True when another reading would hold up the test.</returns>
    internal bool MustRest(WindowPart part) =>
        _readings.TryGetValue(part.Key,out var last) && last.Took>=_slow && clock.GetElapsedTime(last.At)<last.Took*Rest;

    /// <summary>Remembers the content of a part together with its pixels.</summary>
    /// <param name="part">The part.</param>
    /// <param name="frame">The pixels of the window when the content was read.</param>
    /// <param name="content">The content.</param>
    internal void Keep(WindowPart part,Frame frame,PartContent content)=>_known[part.Key]=(part.Area,PixelsOf(frame,part.Area),content);

    /// <summary>Calculates a hash of a region.</summary>
    /// <param name="frame">The pixels of the window.</param>
    /// <param name="area">The region. It is inside the window.</param>
    /// <returns>The hash as text.</returns>
    internal static string PixelsOf(Frame frame,Rectangle area)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for(int y=area.Top;y<area.Bottom;y++) hash.AppendData(frame.Bgra,(y*frame.Width+area.Left)*4,area.Width*4);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>Resolves the authorized window. It decides whether a window may be captured and where its protected parts are.</summary>
internal interface IWindowTarget
{
    /// <summary>Measures the window now. It throws when the window is not the authorized one, is hidden, minimized, closed or unusable.</summary>
    /// <returns>The position of the window and of its protected parts.</returns>
    WindowSnapshot Measure();
}

/// <summary>Reads the pixels of the authorized window and nothing else. It never applies protection.</summary>
internal interface IFrameSource
{
    /// <summary>Reads the pixels of the window.</summary>
    /// <param name="size">The size measured just before.</param>
    /// <returns>The frame, not masked yet.</returns>
    Frame Grab(Size size);
}

/// <summary>Hides the protected parts of a frame in memory. Every later stage sees only the masked frame.</summary>
internal interface IFrameMasker
{
    /// <summary>Masks the frame in place and returns it. A mask that cannot be placed fails the whole frame.</summary>
    /// <param name="frame">The frame to change.</param>
    /// <param name="regions">The regions to hide, in window coordinates.</param>
    /// <returns>The same frame.</returns>
    Frame Mask(Frame frame,IReadOnlyList<Rectangle> regions);
}

/// <summary>Hides each region by painting it black.</summary>
internal sealed class BlackoutMasker : IFrameMasker
{
    /// <inheritdoc/>
    public Frame Mask(Frame frame,IReadOnlyList<Rectangle> regions)
    {
        var canvas=new Rectangle(0,0,frame.Width,frame.Height);
        foreach(var region in regions)
        {
            if(region.Width<=0 || region.Height<=0 || !canvas.IntersectsWith(region))
                throw new InfrastructureException("EvidenceUnavailable: invalid mask.");
            var visible=Rectangle.Intersect(canvas,region);
            for(int y=visible.Top;y<visible.Bottom;y++)
            {
                int start=(y*frame.Width+visible.Left)*4;
                for(int at=start;at<start+visible.Width*4;at+=4)
                    (frame.Bgra[at],frame.Bgra[at+1],frame.Bgra[at+2],frame.Bgra[at+3])=(0,0,0,255);
            }
        }
        return frame;
    }
}

/// <summary>
/// Joins the window target, the frame source and the masker. The window is measured on both sides of the grab. A window that moved, was resized
/// or has protected parts that moved produces no frame, because the mask would not cover what was captured.
/// </summary>
/// <param name="target">Measures the window.</param>
/// <param name="source">Reads the pixels.</param>
/// <param name="masker">Hides the protected parts.</param>
/// <param name="parts">What earlier pictures of the same window found, or null to start without it.</param>
/// <param name="patient">True to read every part that changed. False to hide a slow part for a while instead of holding up the test.</param>
/// <remarks>
/// <para>The order inside one frame:</para>
/// <code language="text">
/// measure --> read pixels --> read the parts that changed --> read pixels again --> measure again --> same place? --> mask --> frame
///                         \--> no part changed ------------------------------/                  \--> EvidenceUnavailable
/// </code>
/// </remarks>
internal sealed class FrameGrabber(IWindowTarget target,IFrameSource source,IFrameMasker masker,CheckedParts? parts=null,bool patient=true)
{
    /// <summary>How often the parts are read before a window that never rests is refused.</summary>
    private const int Attempts=2;
    /// <summary>What is known about the parts of the window.</summary>
    private readonly CheckedParts _parts=parts ?? new(TimeProvider.System);

    /// <summary>Takes one protected picture of the window.</summary>
    /// <returns>The masked frame.</returns>
    /// <exception cref="InfrastructureException">The window or a protected part moved, a protected control is missing or a mask could not be placed.</exception>
    internal Frame Grab()
    {
        var before=target.Measure();
        var (frame,contents,hidden)=Judge(before);
        var after=target.Measure();
        if(before.Area!=after.Area || !before.Protected.SequenceEqual(after.Protected) ||
            !before.Parts.Select(part=>(part.Key,part.Area)).SequenceEqual(after.Parts.Select(part=>(part.Key,part.Area))))
            throw Changed();
        // A control that was not found may be in a hidden part. Then nobody sees it.
        if(hidden.Count==0 && before.Required.Except(before.Found.Concat(contents.SelectMany(content=>content.Found)),StringComparer.Ordinal).Any())
            throw new InfrastructureException("EvidenceUnavailable: protected element missing.");
        return masker.Mask(frame,[..contents.SelectMany(content=>content.Protected),..hidden]);
    }

    /// <summary>Reads the pixels and finds out what is inside each part that they show.</summary>
    /// <param name="window">The measured window.</param>
    /// <returns>The pixels, the content of the parts and the regions of the parts that were not read.</returns>
    private (Frame Frame,List<PartContent> Contents,List<Rectangle> Hidden) Judge(WindowSnapshot window)
    {
        var frame=Pixels(window);
        for(int attempt=0;;attempt++)
        {
            var contents=new List<PartContent>();
            var hidden=new List<Rectangle>();
            var open=new List<WindowPart>();
            foreach(var part in window.Parts)
            {
                if(_parts.Find(part,frame) is {} content) contents.Add(content);
                else if(!patient && _parts.MustRest(part)) hidden.Add(part.Area);
                else open.Add(part);
            }
            if(open.Count==0) return (frame,contents,hidden);
            if(attempt==Attempts) throw Changed();
            var readings=open.ConvertAll(_parts.Read);
            var next=Pixels(window);
            // The reading belongs to these pixels when they did not change meanwhile, or when a second reading gives the same.
            for(int index=0;index<open.Count;index++)
            {
                var part=open[index];
                if(CheckedParts.PixelsOf(frame,part.Area)==CheckedParts.PixelsOf(next,part.Area) ||
                    (patient || !_parts.MustRest(part)) && readings[index].Matches(_parts.Read(part)))
                    _parts.Keep(part,next,readings[index]);
            }
            frame=next;
        }
    }

    /// <summary>Reads the pixels and hides at once what is always hidden.</summary>
    /// <param name="window">The measured window.</param>
    /// <returns>The frame.</returns>
    private Frame Pixels(WindowSnapshot window)
    {
        var frame=source.Grab(window.Area.Size);
        return frame.Width==window.Area.Width && frame.Height==window.Area.Height ? masker.Mask(frame,window.Protected) : throw Changed();
    }

    /// <summary>Creates the refusal of a window that changed during the picture.</summary>
    /// <returns>The failure.</returns>
    private static InfrastructureException Changed()=>new("EvidenceUnavailable: window geometry changed.");
}

/// <summary>Turns a masked frame into the bytes of an image file.</summary>
internal interface IImageEncoder
{
    /// <summary>Encodes one frame.</summary>
    /// <param name="frame">The masked frame.</param>
    /// <returns>The bytes of the image file.</returns>
    byte[] Encode(Frame frame);
}
