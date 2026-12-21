
namespace TalosStep;

/// <summary>The few file operations the store needs. A test replaces them to produce a full disk or a failed move.</summary>
internal interface IEvidenceFiles
{
    /// <summary>Tells whether a folder exists.</summary>
    /// <param name="path">The full path of the folder.</param>
    /// <returns>True when it exists.</returns>
    bool DirectoryExists(string path);

    /// <summary>Creates a folder and its missing parents.</summary>
    /// <param name="path">The full path of the folder.</param>
    void CreateDirectory(string path);

    /// <summary>Writes a whole file.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="bytes">The content.</param>
    void WriteAllBytes(string path,byte[] bytes);

    /// <summary>Moves a file. It never replaces an existing one.</summary>
    /// <param name="from">The current path.</param>
    /// <param name="to">The new path.</param>
    void Move(string from,string to);

    /// <summary>Deletes a file. A file that does not exist is not an error.</summary>
    /// <param name="path">The full path of the file.</param>
    void Delete(string path);

    /// <summary>Bytes available to the current user on the volume that holds the path.</summary>
    /// <param name="path">A folder on the volume.</param>
    /// <returns>The number of bytes.</returns>
    /// <exception cref="IOException">The volume could not be read.</exception>
    long FreeSpace(string path);
}

/// <summary>
/// Persists the files of one attempt. A file is written under a temporary name and then moved to its final name, so a reader never sees half a
/// file. The manifest is published last, so a manifest always describes files that already exist.
/// </summary>
/// <param name="folder">The folder of the attempt.</param>
/// <param name="files">Reads and writes the disk.</param>
internal sealed class EvidenceStore(string folder,IEvidenceFiles files)
{
    /// <summary>Room required before a screenshot is attempted.</summary>
    internal const long ScreenshotSpace=32L*1024*1024;
    /// <summary>Room required before a recording starts. The frames are kept as PNG files until the video is rendered.</summary>
    internal const long VideoSpace=256L*1024*1024;

    /// <summary>The full path of the folder of the attempt.</summary>
    internal string Folder {get;}=folder;

    /// <summary>Returns the path of a file in the folder of the attempt.</summary>
    /// <param name="name">The file name.</param>
    /// <returns>The full path.</returns>
    internal string PathOf(string name)=>Path.Combine(Folder,name);

    /// <summary>Creates the folder of the attempt. An existing folder is never reused, because its files belong to another attempt.</summary>
    /// <exception cref="IOException">The folder already exists.</exception>
    internal void Create()
    {
        if(files.DirectoryExists(Folder)) throw new IOException("The attempt folder already exists.");
        files.CreateDirectory(Folder);
    }

    /// <summary>Checks that the volume has enough room.</summary>
    /// <param name="required">The number of bytes needed.</param>
    /// <exception cref="InfrastructureException">There is less space than required.</exception>
    internal void EnsureSpace(long required)
    {
        if(files.FreeSpace(Folder)<required) throw new InfrastructureException("EvidenceUnavailable: not enough disk space.");
    }

    /// <summary>Writes a file so that a reader sees either all of it or nothing.</summary>
    /// <param name="name">The final file name.</param>
    /// <param name="bytes">The content.</param>
    /// <exception cref="IOException">The disk is full or the final file already exists.</exception>
    internal void Publish(string name,byte[] bytes)
    {
        string path=PathOf(name);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {files.WriteAllBytes(temp,bytes);files.Move(temp,path);}
        finally {files.Delete(temp);}
    }

    /// <summary>Moves a finished, verified file to its final name.</summary>
    /// <param name="temporary">The full path of the finished file.</param>
    /// <param name="name">The final file name.</param>
    internal void Promote(string temporary,string name)=>files.Move(temporary,PathOf(name));

    /// <summary>Deletes a file that is not kept.</summary>
    /// <param name="path">The full path of the file.</param>
    internal void Discard(string path)=>files.Delete(path);
}
