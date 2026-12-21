using System.Drawing;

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
internal sealed record WindowSnapshot(Rectangle Area,IReadOnlyList<Rectangle> Protected);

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
/// <remarks>
/// <para>The order inside one frame:</para>
/// <code language="text">
/// measure --> read pixels --> measure again --> same place? --> mask --> frame
///                                                    \--> EvidenceUnavailable
/// </code>
/// </remarks>
internal sealed class FrameGrabber(IWindowTarget target,IFrameSource source,IFrameMasker masker)
{
    /// <summary>Takes one protected picture of the window.</summary>
    /// <returns>The masked frame.</returns>
    /// <exception cref="InfrastructureException">The window or a protected part moved, or a mask could not be placed.</exception>
    internal Frame Grab()
    {
        var before=target.Measure();
        var frame=source.Grab(before.Area.Size);
        var after=target.Measure();
        if(before.Area!=after.Area || !before.Protected.SequenceEqual(after.Protected) ||
            frame.Width!=before.Area.Width || frame.Height!=before.Area.Height)
            throw new InfrastructureException("EvidenceUnavailable: window geometry changed.");
        return masker.Mask(frame,before.Protected);
    }
}

/// <summary>Turns a masked frame into the bytes of an image file.</summary>
internal interface IImageEncoder
{
    /// <summary>Encodes one frame.</summary>
    /// <param name="frame">The masked frame.</param>
    /// <returns>The bytes of the image file.</returns>
    byte[] Encode(Frame frame);
}
