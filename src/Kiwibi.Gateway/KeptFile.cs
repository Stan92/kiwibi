namespace Kiwibi.Gateway;

/// <summary>Un petit fichier à retrouver après un redémarrage, lisible par ce programme seul : il contient parfois des clés.</summary>
public static class KeptFile
{
    public static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        // Écrit à côté, puis remplacé d'un coup : une coupure de courant ne laisse pas un fichier à moitié écrit.
        using (var writer = new StreamWriter(file + ".new", options)) writer.Write(text);
        File.Move(file + ".new", file, overwrite: true);
    }
}
