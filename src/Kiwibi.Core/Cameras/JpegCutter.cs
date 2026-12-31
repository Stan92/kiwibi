namespace Kiwibi.Core.Cameras;

/// <summary>
/// Découpe une suite d'images JPEG collées l'une à l'autre. Dans une image, l'octet FF est toujours suivi de 00 ou d'un
/// repère : FF D9 n'y apparaît qu'à la fin.
/// </summary>
public sealed class JpegCutter(int maxBytes)
{
    private readonly List<byte> _image = [];
    private byte _before;
    private bool _inside;

    /// <summary>Les images terminées par ces octets. Une image plus grande que la limite est laissée de côté.</summary>
    public IEnumerable<byte[]> Add(ReadOnlyMemory<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            var one = bytes.Span[i];
            if (!_inside && _before == 0xFF && one == 0xD8)
            {
                _inside = true;
                _image.Clear();
                _image.Add(0xFF);
            }
            var ends = _inside && _before == 0xFF && one == 0xD9;
            _before = one;
            if (!_inside) continue;
            if (_image.Count <= maxBytes) _image.Add(one);
            if (!ends) continue;
            _inside = false;
            if (_image.Count <= maxBytes) yield return [.. _image];
        }
    }
}
