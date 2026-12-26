using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>Writes a frame as a PNG file in memory. This is the only place that touches GDI+ for encoding.</summary>
internal sealed class PngImageEncoder : IImageEncoder
{
    /// <inheritdoc/>
    public byte[] Encode(Frame frame)
    {
        using var image=new Bitmap(frame.Width,frame.Height,PixelFormat.Format32bppArgb);
        var data=image.LockBits(new Rectangle(0,0,frame.Width,frame.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        try {Marshal.Copy(frame.Bgra,0,data.Scan0,frame.Bgra.Length);}
        finally {image.UnlockBits(data);}
        using var stream=new MemoryStream();
        image.Save(stream,ImageFormat.Png);
        return stream.ToArray();
    }
}

/// <summary>Reads the pixels of one window handle with PrintWindow. The desktop is never captured, only this window.</summary>
/// <param name="window">The window handle.</param>
internal sealed class PrintWindowSource(nint window) : IFrameSource
{
    /// <summary>Asks a window to draw itself. Flag 2 includes content that the graphics card composes.</summary>
    /// <param name="hwnd">The window handle.</param>
    /// <param name="hdc">The drawing context that receives the picture.</param>
    /// <param name="flags">How to draw.</param>
    /// <returns>True when it worked.</returns>
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd,nint hdc,uint flags);

    /// <inheritdoc/>
    public Frame Grab(Size size)
    {
        using var image=new Bitmap(size.Width,size.Height,PixelFormat.Format24bppRgb);
        using(var graphics=Graphics.FromImage(image))
        {
            var context=graphics.GetHdc();
            try {CaptureRules.EnsureCaptured(PrintWindow(window,context,2));}
            finally {graphics.ReleaseHdc(context);}
        }
        var data=image.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
        try
        {
            var bgra=new byte[size.Width*size.Height*4];
            var row=new byte[size.Width*3];
            for(int y=0;y<size.Height;y++)
            {
                Marshal.Copy(data.Scan0+y*data.Stride,row,0,row.Length);
                for(int x=0;x<size.Width;x++)
                {
                    int to=(y*size.Width+x)*4;
                    (bgra[to],bgra[to+1],bgra[to+2],bgra[to+3])=(row[x*3],row[x*3+1],row[x*3+2],255);
                }
            }
            return new(size.Width,size.Height,bgra);
        }
        finally {image.UnlockBits(data);}
    }
}

/// <summary>
/// Resolves the authorized window through UI Automation. It confirms that the window belongs to the expected process in the current Windows session,
/// that it is visible, restored and of a supported size, and it finds the controls whose automation IDs were declared protected plus every control
/// that looks like it can hold a secret.
/// </summary>
/// <param name="window">The window handle.</param>
/// <param name="pid">The process that must own the window.</param>
/// <param name="declared">The automation IDs that the suite protects.</param>
internal sealed class UiaWindowTarget(nint window,int pid,string[] declared) : IWindowTarget
{
    /// <inheritdoc/>
    public WindowSnapshot Measure()
    {
        CaptureRules.Bounds r=default;
        uint thread=Desktop.GetWindowThreadProcessId(window,out var owner);
        CaptureRules.EnsureTarget(thread!=0,owner,pid,()=>Desktop.InCurrentSession(owner),()=>Desktop.IsIconic(window),
            ()=>Desktop.IsWindowVisible(window),()=>CaptureRules.GetWindowRect(window,out r));
        var area=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        CaptureRules.EnsureSize(area);
        var found=new HashSet<string>(StringComparer.Ordinal);
        var result=new List<Rectangle>();
        // Nobody declared what may be seen in a window of another process, so all of it is hidden.
        var embedded=EmbeddedWindows.In(window,pid);
        result.AddRange(embedded.Select(other=>
        {
            CaptureRules.GetWindowRect(other,out var part);
            return Rectangle.Intersect(new Rectangle(Point.Empty,area.Size),Rectangle.FromLTRB(part.Left-r.Left,part.Top-r.Top,part.Right-r.Left,part.Bottom-r.Top));
        }).Where(part=>part.Width*part.Height>0));
        // One request brings all these facts. Asking a large window for each of them takes many seconds.
        var facts=new CacheRequest();
        foreach(var fact in new[] { UI.ProcessIdProperty,UI.AutomationIdProperty,UI.NameProperty,UI.IsPasswordProperty,UI.ControlTypeProperty,UI.BoundingRectangleProperty })
            facts.Add(fact);
        using var active=facts.Activate();
        var root=UI.FromHandle(window);
        foreach(UI control in EmbeddedWindows.FindAround(root,Condition.TrueCondition,embedded).Prepend(root))
        {
            var properties=control.Cached;
            CaptureRules.EnsureOwner(properties.ProcessId,pid);
            string id=properties.AutomationId;
            bool protect=declared.Contains(id);
            if(protect) found.Add(id);
            if(!protect && !CaptureRules.LooksSensitive(properties.IsPassword,id,properties.Name,properties.ControlType)) continue;
            var bounds=properties.BoundingRectangle;
            CaptureRules.EnsureBounds(bounds);
            var rect=Rectangle.FromLTRB((int)Math.Floor(bounds.Left)-r.Left-4,(int)Math.Floor(bounds.Top)-r.Top-4,
                (int)Math.Ceiling(bounds.Right)-r.Left+4,(int)Math.Ceiling(bounds.Bottom)-r.Top+4);
            CaptureRules.EnsurePlaced(rect,area);
            result.Add(rect);
        }
        CaptureRules.EnsureAllFound(found.Count,declared.Length);
        return new(area,result);
    }
}

/// <summary>The Windows composition of a protected capture: a per-monitor DPI context around a grabber built from the three Windows parts.</summary>
internal static class WindowCapture
{
    /// <summary>Changes how this thread sees DPI. The value -4 means per monitor, version 2.</summary>
    /// <param name="value">The new context.</param>
    /// <returns>The earlier context, or zero when it failed.</returns>
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint value);

    /// <summary>Takes one protected picture of a window.</summary>
    /// <param name="window">The window handle.</param>
    /// <param name="pid">The process that must own the window.</param>
    /// <param name="declared">The automation IDs that the suite protects.</param>
    /// <param name="masker">Hides the protected parts.</param>
    /// <returns>The masked frame.</returns>
    /// <exception cref="InfrastructureException">The window must not or could not be captured.</exception>
    internal static Frame Grab(nint window,int pid,string[] declared,IFrameMasker masker)
    {
        var previous=SetThreadDpiAwarenessContext(-4);
        CaptureRules.EnsureDpiContext(previous);
        try {return new FrameGrabber(new UiaWindowTarget(window,pid,declared),new PrintWindowSource(window),masker).Grab();}
        finally {SetThreadDpiAwarenessContext(previous);}
    }
}
