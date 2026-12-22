using System.Runtime.InteropServices;

namespace TalosStep;

/// <summary>The evidence files of the Windows backend. The free space comes from the volume that holds the path, UNC shares included.</summary>
internal sealed class PhysicalEvidenceFiles : IEvidenceFiles
{
    /// <summary>Reads the free space of a volume.</summary>
    /// <param name="directory">A folder on the volume.</param>
    /// <param name="available">Receives the bytes that this user can use.</param>
    /// <param name="total">Receives the size of the volume.</param>
    /// <param name="free">Receives all the free bytes.</param>
    /// <returns>True when it could be read.</returns>
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool GetDiskFreeSpaceExW(string directory,out ulong available,out ulong total,out ulong free);

    /// <inheritdoc/>
    public bool DirectoryExists(string path)=>Directory.Exists(path);
    /// <inheritdoc/>
    public void CreateDirectory(string path)=>Directory.CreateDirectory(path);
    /// <inheritdoc/>
    public void WriteAllBytes(string path,byte[] bytes)=>File.WriteAllBytes(path,bytes);
    /// <inheritdoc/>
    public void Move(string from,string to)=>File.Move(from,to);
    /// <inheritdoc/>
    public void Delete(string path)=>File.Delete(path);

    /// <inheritdoc/>
    public long FreeSpace(string path)
    {
        // The error is read right after the call. Any code between the two, such as a coverage probe, may reset it.
        bool read=GetDiskFreeSpaceExW(path,out var available,out _,out _);
        int error=Marshal.GetLastPInvokeError();
        if(!read) throw new IOException("The free space could not be read.",error);
        return (long)Math.Min(available,long.MaxValue);
    }
}
