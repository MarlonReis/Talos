using System.Drawing;

namespace TalosStep;

/// <summary>Raw pixels of one window, four bytes per pixel in B, G, R, A order. Alpha is always opaque.</summary>
internal sealed class Frame
{
    internal Frame(int width,int height,byte[] bgra)
    {
        if(width<1 || height<1 || (long)width*height*4!=bgra.Length) throw new InvalidOperationException("EvidenceUnavailable: invalid frame.");
        Width=width;
        Height=height;
        Bgra=bgra;
    }

    internal int Width {get;}
    internal int Height {get;}
    internal byte[] Bgra {get;}

    internal static Frame Solid(int width,int height,Color color)
    {
        var bytes=new byte[checked(width*height*4)];
        for(int i=0;i<bytes.Length;i+=4) (bytes[i],bytes[i+1],bytes[i+2],bytes[i+3])=(color.B,color.G,color.R,255);
        return new(width,height,bytes);
    }

    internal Color Pixel(int x,int y)
    {
        int at=(y*Width+x)*4;
        return Color.FromArgb(Bgra[at+3],Bgra[at+2],Bgra[at+1],Bgra[at]);
    }
}

/// <summary>Where a window is on the screen and which parts of it are protected, in window coordinates.</summary>
internal sealed record WindowSnapshot(Rectangle Area,IReadOnlyList<Rectangle> Protected);

/// <summary>Resolves the authorized window. It decides whether a window may be captured and where its protected parts are.</summary>
internal interface IWindowTarget
{
    /// <summary>Throws when the window is not the authorized one, is hidden, minimized, closed or unusable. It never returns a doubtful window.</summary>
    WindowSnapshot Measure();
}

/// <summary>Reads the pixels of the authorized window and nothing else. It never applies protection.</summary>
internal interface IFrameSource
{
    Frame Grab(Size size);
}

/// <summary>Hides the protected parts of a frame in memory. Every later stage sees only the masked frame.</summary>
internal interface IFrameMasker
{
    /// <summary>Masks the frame in place and returns it. A mask that cannot be placed fails the whole frame.</summary>
    Frame Mask(Frame frame,IReadOnlyList<Rectangle> regions);
}

internal sealed class BlackoutMasker : IFrameMasker
{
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
internal sealed class FrameGrabber(IWindowTarget target,IFrameSource source,IFrameMasker masker)
{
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

internal interface IImageEncoder
{
    byte[] Encode(Frame frame);
}
