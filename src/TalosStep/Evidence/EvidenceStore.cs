using System.Runtime.InteropServices;

namespace TalosStep;

/// <summary>The few file operations the store needs. A test replaces them to produce a full disk or a failed move.</summary>
internal interface IEvidenceFiles
{
    bool DirectoryExists(string path);
    void CreateDirectory(string path);
    void WriteAllBytes(string path,byte[] bytes);
    void Move(string from,string to);
    void Delete(string path);
    /// <summary>Bytes available to the current user on the volume that holds the path.</summary>
    long FreeSpace(string path);
}

internal sealed class PhysicalEvidenceFiles : IEvidenceFiles
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool GetDiskFreeSpaceExW(string directory,out ulong available,out ulong total,out ulong free);

    public bool DirectoryExists(string path)=>Directory.Exists(path);
    public void CreateDirectory(string path)=>Directory.CreateDirectory(path);
    public void WriteAllBytes(string path,byte[] bytes)=>File.WriteAllBytes(path,bytes);
    public void Move(string from,string to)=>File.Move(from,to);
    public void Delete(string path)=>File.Delete(path);

    public long FreeSpace(string path)
    {
        // The error is read right after the call. Any code between the two, such as a coverage probe, may reset it.
        bool read=GetDiskFreeSpaceExW(path,out var available,out _,out _);
        int error=Marshal.GetLastPInvokeError();
        if(!read) throw new IOException("The free space could not be read.",error);
        return (long)Math.Min(available,long.MaxValue);
    }
}

/// <summary>
/// Persists the files of one attempt. A file is written under a temporary name and then moved to its final name, so a reader never sees half a
/// file. The manifest is published last, so a manifest always describes files that already exist.
/// </summary>
internal sealed class EvidenceStore(string folder,IEvidenceFiles files)
{
    /// <summary>Room required before a screenshot is attempted.</summary>
    internal const long ScreenshotSpace=32L*1024*1024;
    /// <summary>Room required before a recording starts. The frames are kept as PNG files until the video is rendered.</summary>
    internal const long VideoSpace=256L*1024*1024;

    internal string Folder {get;}=folder;

    internal string PathOf(string name)=>Path.Combine(Folder,name);

    /// <summary>Creates the folder of the attempt. An existing folder is never reused, because its files belong to another attempt.</summary>
    internal void Create()
    {
        if(files.DirectoryExists(Folder)) throw new IOException("The attempt folder already exists.");
        files.CreateDirectory(Folder);
    }

    internal void EnsureSpace(long required)
    {
        if(files.FreeSpace(Folder)<required) throw new InfrastructureException("EvidenceUnavailable: not enough disk space.");
    }

    internal void Publish(string name,byte[] bytes)
    {
        string path=PathOf(name);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {files.WriteAllBytes(temp,bytes);files.Move(temp,path);}
        finally {files.Delete(temp);}
    }

    /// <summary>Moves a finished, verified file to its final name.</summary>
    internal void Promote(string temporary,string name)=>files.Move(temporary,PathOf(name));

    internal void Discard(string path)=>files.Delete(path);
}
