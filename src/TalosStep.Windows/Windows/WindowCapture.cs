using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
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
        var canvas=new Rectangle(Point.Empty,area.Size);
        // Nobody declared what may be seen in a window of another process, so all of it is hidden.
        var embedded=EmbeddedWindows.In(window,pid);
        var hidden=embedded.Select(other=>Rectangle.Intersect(canvas,PlaceOf(other,r))).Where(part=>part.Width*part.Height>0).ToList();
        var root=UI.FromHandle(window);
        var facts=Facts();
        var direct=new List<UI> { root.GetUpdatedCache(facts) };
        var parts=new List<WindowPart>();
        UI[] children;
        using(facts.Activate()) children=[..root.FindAll(TreeScope.Children,Condition.TrueCondition).Cast<UI>()];
        foreach(var child in children)
        {
            nint handle=child.Cached.NativeWindowHandle;
            if(embedded.Contains(handle)) continue;
            var place=Rectangle.Intersect(canvas,PlaceOf(handle,r));
            // Windows cuts the content of a child window at its edge. Anything else can draw outside its place, so it is read every time.
            if(EmbeddedWindows.IsDirectChild(handle,window) && place.Width*place.Height>0)
                parts.Add(new(handle.ToString(CultureInfo.InvariantCulture),place,()=>Read([child.GetUpdatedCache(facts),..Inside(child,embedded)],r,area)));
            else direct.AddRange([child,..Inside(child,embedded)]);
        }
        var content=Read(direct,r,area);
        return new(area,[..hidden,..content.Protected]) { Parts=parts,Found=content.Found,Required=declared };
    }

    /// <summary>One request brings all these facts of a control. Asking a large window for each of them takes many seconds.</summary>
    /// <returns>The request.</returns>
    private static CacheRequest Facts()
    {
        var facts=new CacheRequest();
        foreach(var fact in new[] { UI.ProcessIdProperty,UI.AutomationIdProperty,UI.NameProperty,UI.IsPasswordProperty,UI.ControlTypeProperty,
            UI.BoundingRectangleProperty,UI.NativeWindowHandleProperty }) facts.Add(fact);
        return facts;
    }

    /// <summary>Lists the controls inside a control, with their facts.</summary>
    /// <param name="control">The control.</param>
    /// <param name="embedded">The windows of other processes, which are left out.</param>
    /// <returns>The controls.</returns>
    private static List<UI> Inside(UI control,List<nint> embedded)
    {
        using var active=Facts().Activate();
        return [..EmbeddedWindows.FindAround(control,Condition.TrueCondition,embedded)];
    }

    /// <summary>Reads where a window is, measured from the corner of the captured window.</summary>
    /// <param name="handle">The window handle.</param>
    /// <param name="origin">The rectangle of the captured window.</param>
    /// <returns>The place. It is empty when there is no such window.</returns>
    private static Rectangle PlaceOf(nint handle,CaptureRules.Bounds origin)
    {
        CaptureRules.GetWindowRect(handle,out var place);
        return Rectangle.FromLTRB(place.Left-origin.Left,place.Top-origin.Top,place.Right-origin.Left,place.Bottom-origin.Top);
    }

    /// <summary>Finds which controls must be hidden and where they are.</summary>
    /// <param name="controls">The controls, with their facts.</param>
    /// <param name="r">The rectangle of the window as Windows gave it.</param>
    /// <param name="area">The same rectangle.</param>
    /// <returns>The regions and the declared controls.</returns>
    private PartContent Read(IEnumerable<UI> controls,CaptureRules.Bounds r,Rectangle area)
    {
        var found=new List<string>();
        var result=new List<Rectangle>();
        foreach(var control in controls)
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
        return new(result,found);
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
    /// <param name="parts">What earlier pictures found, or null to start without it.</param>
    /// <param name="patient">False to hide a slow part for a while instead of holding up the test.</param>
    /// <returns>The masked frame.</returns>
    /// <exception cref="InfrastructureException">The window must not or could not be captured.</exception>
    internal static Frame Grab(nint window,int pid,string[] declared,IFrameMasker masker,CheckedParts? parts=null,bool patient=true)
    {
        var previous=SetThreadDpiAwarenessContext(-4);
        CaptureRules.EnsureDpiContext(previous);
        try {return new FrameGrabber(new UiaWindowTarget(window,pid,declared),new PrintWindowSource(window),masker,parts,patient).Grab();}
        finally {SetThreadDpiAwarenessContext(previous);}
    }
}
