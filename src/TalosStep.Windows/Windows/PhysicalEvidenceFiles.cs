using System.Runtime.InteropServices;

namespace TalosStep;

/// <summary>The evidence files of the Windows backend. The free space comes from the volume that holds the path, UNC shares included.</summary>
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
