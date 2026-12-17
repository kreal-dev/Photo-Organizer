using System.Buffers.Binary;
using System.Text;

namespace PhotoOrganizer.Core;

/// <summary>
/// Reads Apple's binary property lists (bplist00), the files the Mac app keeps its caches in: dictionaries become
/// Dictionary&lt;string, object?&gt;, arrays List&lt;object?&gt;, data byte[], dates DateTime (UTC), integers long,
/// reals double, booleans bool, strings string. Null for a file that is not one.
/// </summary>
public static class BinaryPlist
{
    public static object? Read(string path)
    {
        try
        {
            return Parse(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            return null;
        }
    }

    public static object? Parse(byte[] data)
    {
        if (data.Length < 40 || !data.AsSpan(0, 8).SequenceEqual("bplist00"u8)) return null;
        try
        {
            var trailer = data.AsSpan(data.Length - 32);
            int offsetSize = trailer[6], refSize = trailer[7];
            long count = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer[8..]);
            long top = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer[16..]);
            long table = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer[24..]);
            if (count <= 0 || top >= count || table + count * offsetSize > data.Length) return null;
            var reader = new Reader(data, offsetSize, refSize, table, count);
            return reader.Object(top, 0);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    sealed class Reader(byte[] data, int offsetSize, int refSize, long table, long count)
    {
        static readonly DateTime Epoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        long Number(long at, int size)
        {
            long value = 0;
            for (int i = 0; i < size; i++) value = value << 8 | data[at + i];
            return value;
        }

        long Offset(long index) => Number(table + index * offsetSize, offsetSize);

        /// <summary>The length that follows a marker whose low half is 15, and where what it counts starts.</summary>
        (long Length, long Start) Length(long at)
        {
            int low = data[at] & 0x0f;
            if (low != 15) return (low, at + 1);
            int marker = data[at + 1];
            if ((marker & 0xf0) != 0x10) throw new InvalidDataException();
            int size = 1 << (marker & 0x0f);
            return (Number(at + 2, size), at + 2 + size);
        }

        public object? Object(long index, int depth)
        {
            if (index < 0 || index >= count || depth > 32) throw new InvalidDataException();
            long at = Offset(index);
            int marker = data[at];
            switch (marker >> 4)
            {
                case 0x0:
                    return marker switch { 0x08 => false, 0x09 => true, _ => null };
                case 0x1:
                {
                    int size = 1 << (marker & 0x0f);
                    // Eight bytes are signed; sixteen hold the value in their last eight.
                    return size == 16 ? Number(at + 9, 8) : size == 8 ? Number(at + 1, 8) : Number(at + 1, size);
                }
                case 0x2:
                    return (marker & 0x0f) == 2
                        ? BitConverter.Int32BitsToSingle((int)Number(at + 1, 4))
                        : BitConverter.Int64BitsToDouble(Number(at + 1, 8));
                case 0x3:
                    return Epoch.AddSeconds(BitConverter.Int64BitsToDouble(Number(at + 1, 8)));
                case 0x4:
                {
                    var (length, start) = Length(at);
                    return data.AsSpan((int)start, (int)length).ToArray();
                }
                case 0x5:
                {
                    var (length, start) = Length(at);
                    return Encoding.ASCII.GetString(data, (int)start, (int)length);
                }
                case 0x6:
                {
                    var (length, start) = Length(at);
                    return Encoding.BigEndianUnicode.GetString(data, (int)start, (int)length * 2);
                }
                case 0x8:
                    return Number(at + 1, (marker & 0x0f) + 1);
                case 0xA:
                case 0xC:
                {
                    var (length, start) = Length(at);
                    var list = new List<object?>((int)Math.Min(length, 1 << 20));
                    for (long i = 0; i < length; i++) list.Add(Object(Number(start + i * refSize, refSize), depth + 1));
                    return list;
                }
                case 0xD:
                {
                    var (length, start) = Length(at);
                    var map = new Dictionary<string, object?>((int)Math.Min(length, 1 << 20));
                    for (long i = 0; i < length; i++)
                    {
                        if (Object(Number(start + i * refSize, refSize), depth + 1) is not string key) continue;
                        map[key] = Object(Number(start + (length + i) * refSize, refSize), depth + 1);
                    }
                    return map;
                }
                default:
                    throw new InvalidDataException();
            }
        }
    }
}
