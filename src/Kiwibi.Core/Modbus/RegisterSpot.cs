using System.Buffers.Binary;
using System.Globalization;

namespace Kiwibi.Core.Modbus;

/// <summary>Les quatre tables d'une machine Modbus. Les deux dernières ne contiennent que des oui ou non.</summary>
public enum RegisterArea { Input, Holding, Coil, Discrete }

/// <summary>Comment se lit un nombre. Une case fait 16 bits : les grands nombres en prennent deux ou quatre.</summary>
public enum RegisterShape { Int16, UInt16, Int32, UInt32, Int64, UInt64, Float32, Float64, Bit }

/// <summary>L'ordre des morceaux d'un grand nombre : il change d'une marque à l'autre.</summary>
public enum RegisterOrder { Usual, Words, Bytes, Both }

/// <summary>Où se trouve une valeur dans une machine, et sous quelle forme. S'écrit « input:1:int16 » ou « holding:40:float32:words ».</summary>
/// <param name="Address">Le numéro réellement envoyé, qui commence à 0 : pas toujours celui de la notice.</param>
/// <param name="Bit">Pour un oui ou non rangé dans une case : lequel de ses 16 bits.</param>
public sealed record RegisterSpot(RegisterArea Area, int Address, RegisterShape Shape, RegisterOrder Order = RegisterOrder.Usual, int Bit = 0)
{
    public const int MaxAddress = 65535;

    /// <summary>Le nombre de cases qu'elle occupe.</summary>
    public int Count => Shape switch
    {
        RegisterShape.Int32 or RegisterShape.UInt32 or RegisterShape.Float32 => 2,
        RegisterShape.Int64 or RegisterShape.UInt64 or RegisterShape.Float64 => 4,
        _ => 1,
    };

    public RegisterBlock Block => new(Area, Address, Count);

    private static bool HasBitsOnly(RegisterArea area) => area is RegisterArea.Coil or RegisterArea.Discrete;

    public override string ToString()
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{Word(Area)}:{Address}:{Word(Shape)}");
        return Order != RegisterOrder.Usual ? $"{text}:{Word(Order)}" : Shape == RegisterShape.Bit && !HasBitsOnly(Area) ? $"{text}:{Bit}" : text;
    }

    private static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    /// <summary>Null si ce texte n'en est pas une.</summary>
    public static RegisterSpot? Parse(string? text)
    {
        var parts = (text ?? "").Split(':');
        if (parts.Length is < 3 or > 4 || !Find(parts[0], out RegisterArea area) || !Whole(parts[1], MaxAddress, out var address)
            || !Find(parts[2], out RegisterShape shape)) return null;
        var spot = new RegisterSpot(area, address, shape);
        if (HasBitsOnly(area) && shape != RegisterShape.Bit) return null;
        if (parts.Length == 4)
        {
            if (shape == RegisterShape.Bit)
            {
                if (HasBitsOnly(area) || !Whole(parts[3], 15, out var bit)) return null;
                spot = spot with { Bit = bit };
            }
            else if (Find(parts[3], out RegisterOrder order)) spot = spot with { Order = order };
            else return null;
        }
        return address + spot.Count - 1 > MaxAddress ? null : spot;
    }

    private static bool Whole(string text, int max, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= max;

    private static bool Find<T>(string word, out T value) where T : struct, Enum
    {
        value = default;
        return word.Length > 0 && char.IsAsciiLetterLower(word[0]) && Enum.TryParse(word, ignoreCase: true, out value);
    }

    /// <summary>Le nombre écrit dans ces cases ; null s'il n'y en a pas assez, ou si ce n'est pas un nombre.</summary>
    /// <param name="words">À partir de la première case de cette valeur. Un oui ou non vaut 1 ou 0.</param>
    public double? Read(ReadOnlySpan<ushort> words)
    {
        if (words.Length < Count) return null;
        if (Shape == RegisterShape.Bit) return HasBitsOnly(Area) ? words[0] & 1 : words[0] >> Bit & 1;
        Span<byte> bytes = stackalloc byte[Count * 2];
        for (var i = 0; i < Count; i++)
        {
            var word = words[Order is RegisterOrder.Words or RegisterOrder.Both ? Count - 1 - i : i];
            if (Order is RegisterOrder.Bytes or RegisterOrder.Both) word = BinaryPrimitives.ReverseEndianness(word);
            BinaryPrimitives.WriteUInt16BigEndian(bytes[(i * 2)..], word);
        }
        double value = Shape switch
        {
            RegisterShape.Int16 => BinaryPrimitives.ReadInt16BigEndian(bytes),
            RegisterShape.UInt16 => BinaryPrimitives.ReadUInt16BigEndian(bytes),
            RegisterShape.Int32 => BinaryPrimitives.ReadInt32BigEndian(bytes),
            RegisterShape.UInt32 => BinaryPrimitives.ReadUInt32BigEndian(bytes),
            RegisterShape.Int64 => BinaryPrimitives.ReadInt64BigEndian(bytes),
            RegisterShape.UInt64 => BinaryPrimitives.ReadUInt64BigEndian(bytes),
            // Par son écriture la plus courte : 21.4 sur 32 bits donnerait sinon 21,399999618530273.
            RegisterShape.Float32 => double.Parse(BinaryPrimitives.ReadSingleBigEndian(bytes).ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
            _ => BinaryPrimitives.ReadDoubleBigEndian(bytes),
        };
        return double.IsFinite(value) ? value : null;
    }

    /// <summary>L'inverse de <see cref="Read"/> : ce qu'il faut écrire dans ces cases. Null si ce nombre n'y tient pas.</summary>
    public ushort[]? Write(double value)
    {
        if (!double.IsFinite(value)) return null;
        if (HasBitsOnly(Area)) return value is 0 or 1 ? [(ushort)value] : null;
        Span<byte> bytes = stackalloc byte[Count * 2];
        // Les bornes des grands entiers ne s'écrivent pas exactement en virgule flottante : la conversion les vérifie.
        try
        {
            switch (Shape)
            {
                case RegisterShape.Int16: BinaryPrimitives.WriteInt16BigEndian(bytes, checked((short)value)); break;
                case RegisterShape.UInt16: BinaryPrimitives.WriteUInt16BigEndian(bytes, checked((ushort)value)); break;
                case RegisterShape.Int32: BinaryPrimitives.WriteInt32BigEndian(bytes, checked((int)value)); break;
                case RegisterShape.UInt32: BinaryPrimitives.WriteUInt32BigEndian(bytes, checked((uint)value)); break;
                case RegisterShape.Int64: BinaryPrimitives.WriteInt64BigEndian(bytes, checked((long)value)); break;
                case RegisterShape.UInt64: BinaryPrimitives.WriteUInt64BigEndian(bytes, checked((ulong)value)); break;
                case RegisterShape.Float32 when float.IsFinite((float)value): BinaryPrimitives.WriteSingleBigEndian(bytes, (float)value); break;
                case RegisterShape.Float64: BinaryPrimitives.WriteDoubleBigEndian(bytes, value); break;
                default: return null;
            }
        }
        catch (OverflowException) { return null; }
        var words = new ushort[Count];
        for (var i = 0; i < Count; i++)
        {
            var word = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i * 2)..]);
            words[Order is RegisterOrder.Words or RegisterOrder.Both ? Count - 1 - i : i] =
                Order is RegisterOrder.Bytes or RegisterOrder.Both ? BinaryPrimitives.ReverseEndianness(word) : word;
        }
        return words;
    }
}

/// <summary>Une question à poser à une machine : des cases qui se suivent.</summary>
public sealed record RegisterBlock(RegisterArea Area, int Start, int Count)
{
    /// <summary>Le plus que la norme permette pour des nombres est 125 ; beaucoup de machines en refusent autant.</summary>
    public const int MaxCount = 100;

    public bool Holds(RegisterBlock other) => other.Area == Area && other.Start >= Start && other.Start + other.Count <= Start + Count;

    /// <summary>
    /// Le moins de questions possible, sans jamais lire une case que personne n'a demandée : bien des machines refusent
    /// toute la question pour une seule case qui n'existe pas.
    /// </summary>
    public static List<RegisterBlock> Of(IEnumerable<RegisterSpot> spots)
    {
        var blocks = new List<RegisterBlock>();
        foreach (var spot in spots.OrderBy(s => s.Area).ThenBy(s => s.Address))
        {
            var end = spot.Address + spot.Count;
            if (blocks is [.., var last] && last.Area == spot.Area && spot.Address <= last.Start + last.Count && end - last.Start <= MaxCount)
                blocks[^1] = last with { Count = Math.Max(last.Count, end - last.Start) };
            else blocks.Add(new(spot.Area, spot.Address, spot.Count));
        }
        return blocks;
    }
}
