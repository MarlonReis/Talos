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
    [StructLayout(LayoutKind.Sequential)]
    internal struct Bounds { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd,out Bounds rect);
    private static readonly Regex _sensitive=new(@"cpf|password|passcode|secret|token|credential|\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    /// <summary>True for a control that can hold a secret even though nobody declared it: a password box, an edit box, a document or a sensitive label.</summary>
    internal static bool LooksSensitive(bool isPassword,string automationId,string name,ControlType type) =>
        isPassword || _sensitive.IsMatch(automationId) || _sensitive.IsMatch(name) || type==ControlType.Edit || type==ControlType.Document;

    internal static void EnsureDpiContext(nint previous)
    {
        if(previous==0) throw new InfrastructureException("EvidenceUnavailable: unknown DPI context.");
    }

    internal static void EnsureCaptured(bool captured)
    {
        if(!captured) throw new InfrastructureException("EvidenceUnavailable: capture failed.");
    }

    internal static void EnsureTarget(bool hasThread,int owner,int pid,Func<bool> sameSession,Func<bool> iconic,Func<bool> visible,Func<bool> hasBounds)
    {
        if(!hasThread || owner!=pid || !sameSession() || iconic() || !visible() || !hasBounds())
            throw new InfrastructureException("EvidenceUnavailable: invalid capture target.");
    }

    internal static void EnsureSize(Rectangle area)
    {
        if(area.Width is <2 or >8192 || area.Height is <2 or >8192 || (long)area.Width*area.Height>20000000)
            throw new InfrastructureException("EvidenceUnavailable: unsupported window size.");
    }

    internal static void EnsureOwner(int actual,int pid)
    {
        if(actual!=pid) throw new InfrastructureException("EvidenceUnavailable: mixed owners.");
    }

    internal static void EnsureBounds(System.Windows.Rect bounds)
    {
        if(bounds.IsEmpty || !double.IsFinite(bounds.X+bounds.Y+bounds.Width+bounds.Height) || bounds.Width<1 || bounds.Height<1)
            throw new InfrastructureException("EvidenceUnavailable: a mask could not be placed.");
    }

    internal static void EnsurePlaced(Rectangle mask,Rectangle area)
    {
        if(!mask.IntersectsWith(new Rectangle(0,0,area.Width,area.Height)))
            throw new InfrastructureException("EvidenceUnavailable: a mask is outside the window.");
    }

    internal static void EnsureAllFound(int found,int expected)
    {
        if(found!=expected) throw new InfrastructureException("EvidenceUnavailable: protected element missing.");
    }
}
