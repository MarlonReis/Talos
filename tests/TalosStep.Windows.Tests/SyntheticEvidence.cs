using System.Drawing;
using System.IO;

namespace TalosStep.Integration;

/// <summary>
/// A window that lives in memory. A test decides what each measurement and each grab returns, so pixels, movement, resizing and refusals can be
/// reproduced exactly without a desktop. It is both the window target and the frame source.
/// </summary>
internal sealed class SyntheticWindow : IWindowTarget, IFrameSource
{
    private int _measures;

    internal Func<int, WindowSnapshot> OnMeasure { get; init; } = _ => throw new InvalidOperationException("No measurement was scripted.");
    internal Func<Size, Frame> OnGrab { get; init; } = size => Frame.Solid(size.Width, size.Height, Color.White);
    internal int Grabs { get; private set; }

    public WindowSnapshot Measure() => OnMeasure(_measures++);

    public Frame Grab(Size size)
    {
        Grabs++;
        return OnGrab(size);
    }
}

/// <summary>An in-memory file system for the evidence store. It can run out of space, refuse a move or lose a delete, and it records every call.</summary>
internal sealed class SyntheticFiles : IEvidenceFiles
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);

    internal List<string> Calls { get; } = [];
    internal long Free { get; set; } = long.MaxValue;
    /// <summary>Writes larger than this many bytes in total fail like a full disk.</summary>
    internal long? Capacity { get; set; }
    internal Func<string, bool> FailMove { get; set; } = _ => false;
    internal IReadOnlyCollection<string> Names => _files.Keys;

    internal byte[] Read(string path) => _files[path];

    public bool DirectoryExists(string path) => _directories.Contains(path);

    public void CreateDirectory(string path)
    {
        Calls.Add("create " + path);
        _directories.Add(path);
    }

    public void WriteAllBytes(string path, byte[] bytes)
    {
        Calls.Add("write " + Path.GetFileName(path));
        if (Capacity is long limit && _files.Values.Sum(b => (long)b.Length) + bytes.Length > limit)
            throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        _files[path] = bytes;
    }

    public void Move(string from, string to)
    {
        Calls.Add("move " + Path.GetFileName(to));
        if (FailMove(to)) throw new IOException("The file is in use.");
        _files[to] = _files[from];
        _files.Remove(from);
    }

    public void Delete(string path)
    {
        Calls.Add("delete " + Path.GetFileName(path));
        _files.Remove(path);
    }

    public long FreeSpace(string path) => Free;
}
