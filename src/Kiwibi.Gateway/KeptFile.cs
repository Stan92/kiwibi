namespace Kiwibi.Gateway;

/// <summary>Un petit fichier à retrouver après un redémarrage, lisible par ce programme seul : il contient parfois des clés.</summary>
public static class KeptFile
{
    public static void Write(string file, string text) => Write(file, writer => writer.Write(text));

    public static void Write(string file, IEnumerable<string> lines) => Write(file, writer => WriteLines(writer, lines));

    private static void Write(string file, Action<StreamWriter> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        // Écrit à côté, puis remplacé d'un coup : une coupure de courant ne laisse pas un fichier à moitié écrit.
        Save(file + ".new", FileMode.Create, write);
        File.Move(file + ".new", file, overwrite: true);
    }

    /// <summary>Ajoute ces lignes à la fin. Une coupure de courant peut couper la dernière.</summary>
    public static void Append(string file, IEnumerable<string> lines) => Save(file, FileMode.Append, writer => WriteLines(writer, lines));

    private static void WriteLines(StreamWriter writer, IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            writer.Write(line);
            writer.Write('\n');
        }
    }

    private static void Save(string file, FileMode mode, Action<StreamWriter> write)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(file, options);
        using var writer = new StreamWriter(stream);
        write(writer);
        writer.Flush();
        stream.Flush(flushToDisk: true);   // sinon, le système peut attendre une demi-minute avant d'écrire
    }
}
