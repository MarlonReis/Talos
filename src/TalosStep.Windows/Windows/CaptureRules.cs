using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace TalosStep;

/// <summary>
/// The reasons a window or a mask is refused. Each method states one reason and throws a message that is safe to log: it names the rule and never a
/// value from the window. A refused frame is never encoded.
/// </summary>
internal static class CaptureRules
{
    /// <summary>A window rectangle in screen pixels, with the layout that Windows expects.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Bounds
    {
        /// <summary>The four edges in screen pixels.</summary>
        public int Left,Top,Right,Bottom;
    }

    /// <summary>Reads the rectangle of a window.</summary>
    /// <param name="hwnd">The window handle.</param>
    /// <param name="rect">Receives the rectangle.</param>
    /// <returns>True when it could be read.</returns>
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd,out Bounds rect);
    /// <summary>Matches names and IDs that suggest a secret, and text with the shape of a Brazilian CPF number.</summary>
    private static readonly Regex _sensitive=new(@"cpf|password|passcode|secret|token|credential|\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    /// <summary>True for a control that can hold a secret even though nobody declared it: a password box, an edit box, a document or a sensitive label.</summary>
    /// <param name="isPassword">True when the control says that it is a password box.</param>
    /// <param name="automationId">The automation ID of the control.</param>
    /// <param name="name">The accessible name of the control.</param>
    /// <param name="type">The control type.</param>
    /// <returns>True when the control must be hidden.</returns>
    internal static bool LooksSensitive(bool isPassword,string automationId,string name,ControlType type) =>
        isPassword || _sensitive.IsMatch(automationId) || _sensitive.IsMatch(name) || type==ControlType.Edit || type==ControlType.Document;

    /// <summary>Refuses a capture whose DPI context could not be set, because its masks could be misplaced.</summary>
    /// <param name="previous">The earlier context that Windows returned. Zero means failure.</param>
    /// <exception cref="InfrastructureException">The context is unknown.</exception>
    internal static void EnsureDpiContext(nint previous)
    {
        if(previous==0) throw new InfrastructureException("EvidenceUnavailable: unknown DPI context.");
    }

    /// <summary>Refuses a window whose pixels could not be read.</summary>
    /// <param name="captured">The answer of Windows.</param>
    /// <exception cref="InfrastructureException">The read failed.</exception>
    internal static void EnsureCaptured(bool captured)
    {
        if(!captured) throw new InfrastructureException("EvidenceUnavailable: capture failed.");
    }

    /// <summary>
    /// Refuses a window that is not the authorized one or that cannot be seen. The facts are read in order, and only while the earlier
    /// ones are good.
    /// </summary>
    /// <param name="hasThread">True when the window still exists.</param>
    /// <param name="owner">The process that owns the window.</param>
    /// <param name="pid">The process that is allowed.</param>
    /// <param name="sameSession">Tells whether the owner runs in this Windows session.</param>
    /// <param name="iconic">Tells whether the window is minimized.</param>
    /// <param name="visible">Tells whether the window is visible.</param>
    /// <param name="hasBounds">Reads the rectangle and tells whether that worked.</param>
    /// <exception cref="InfrastructureException">The window must not be captured.</exception>
    internal static void EnsureTarget(bool hasThread,int owner,int pid,Func<bool> sameSession,Func<bool> iconic,Func<bool> visible,Func<bool> hasBounds)
    {
        if(!hasThread || owner!=pid || !sameSession() || iconic() || !visible() || !hasBounds())
            throw new InfrastructureException("EvidenceUnavailable: invalid capture target.");
    }

    /// <summary>Refuses a window smaller than 2 or larger than 8192 pixels on a side, or with more than 20 million pixels.</summary>
    /// <param name="area">The rectangle of the window.</param>
    /// <exception cref="InfrastructureException">The size is not supported.</exception>
    internal static void EnsureSize(Rectangle area)
    {
        if(area.Width is <2 or >8192 || area.Height is <2 or >8192 || (long)area.Width*area.Height>20000000)
            throw new InfrastructureException("EvidenceUnavailable: unsupported window size.");
    }

    /// <summary>Refuses a window that holds a control of another process.</summary>
    /// <param name="actual">The process that owns the control.</param>
    /// <param name="pid">The process that is allowed.</param>
    /// <exception cref="InfrastructureException">The owners are different.</exception>
    internal static void EnsureOwner(int actual,int pid)
    {
        if(actual!=pid) throw new InfrastructureException("EvidenceUnavailable: mixed owners.");
    }

    /// <summary>Refuses a protected control without a real position on the screen.</summary>
    /// <param name="bounds">The rectangle that UI Automation reported.</param>
    /// <exception cref="InfrastructureException">The rectangle is empty, infinite or smaller than one pixel.</exception>
    internal static void EnsureBounds(System.Windows.Rect bounds)
    {
        if(bounds.IsEmpty || !double.IsFinite(bounds.X+bounds.Y+bounds.Width+bounds.Height) || bounds.Width<1 || bounds.Height<1)
            throw new InfrastructureException("EvidenceUnavailable: a mask could not be placed.");
    }

    /// <summary>Refuses a mask that does not touch the window.</summary>
    /// <param name="mask">The region to hide, in window coordinates.</param>
    /// <param name="area">The rectangle of the window.</param>
    /// <exception cref="InfrastructureException">The mask is outside the window.</exception>
    internal static void EnsurePlaced(Rectangle mask,Rectangle area)
    {
        if(!mask.IntersectsWith(new Rectangle(0,0,area.Width,area.Height)))
            throw new InfrastructureException("EvidenceUnavailable: a mask is outside the window.");
    }

    /// <summary>Refuses a picture when a declared control is missing, because it could not be hidden.</summary>
    /// <param name="found">The number of declared controls that were found.</param>
    /// <param name="expected">The number of declared controls.</param>
    /// <exception cref="InfrastructureException">The numbers are different.</exception>
    internal static void EnsureAllFound(int found,int expected)
    {
        if(found!=expected) throw new InfrastructureException("EvidenceUnavailable: protected element missing.");
    }
}
