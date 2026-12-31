namespace Kiwibi.Demo;

/// <summary>
/// Les photos de la caméra virtuelle : libres de droits (CC0), avec leurs sources dans photos/SOURCES.md. Une
/// personne de dos pour « person », une pièce vide pour le reste (mouvement, photo demandée), tirées au hasard.
/// </summary>
public static class DemoPhotos
{
    private static readonly Lazy<(byte[][] People, byte[][] Empty)> Loaded = new(() =>
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "photos");
        byte[][] Read(string prefix) => [.. Directory.GetFiles(folder, $"{prefix}-*.jpg").Order().Select(File.ReadAllBytes)];
        return (Read("person"), Read("empty"));
    });

    public static byte[] For(string type)
    {
        var (people, empty) = Loaded.Value;
        var choices = type == "person" ? people : empty;
        return choices[Random.Shared.Next(choices.Length)];
    }
}
