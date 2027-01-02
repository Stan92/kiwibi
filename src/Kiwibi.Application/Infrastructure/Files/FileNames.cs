namespace Kiwibi.Application.Infrastructure.Files;

public static class FileNames
{
    /// <summary>Un nom de fichier sans caractère qu'un système refuse, ni plus long que demandé.</summary>
    public static string Clean(string? name, int longest)
    {
        var clean = new string([.. (name ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c) && !"<>:\"/\\|?*".Contains(c) && !char.IsControl(c))]).Trim();
        return clean.Length > longest ? clean[..longest].TrimEnd() : clean;
    }
}
