using System.Buffers.Binary;
using System.Text;

namespace AirPrintLink.Core.Ipp;

/// <summary>Serializes an <see cref="IppResponse"/> to the RFC 8010 binary encoding.</summary>
public static class IppWriter
{
    public static byte[] Write(IppResponse msg)
    {
        using var ms = new MemoryStream();

        Span<byte> hdr = stackalloc byte[8];
        hdr[0] = msg.VersionMajor;
        hdr[1] = msg.VersionMinor;
        BinaryPrimitives.WriteInt16BigEndian(hdr.Slice(2, 2), (short)msg.Status);
        BinaryPrimitives.WriteInt32BigEndian(hdr.Slice(4, 4), msg.RequestId);
        ms.Write(hdr);

        foreach (var group in msg.Groups)
        {
            ms.WriteByte((byte)group.DelimiterTag);
            foreach (var attr in group.Attributes)
                WriteAttribute(ms, attr);
        }

        ms.WriteByte((byte)IppTag.EndOfAttributes);
        return ms.ToArray();
    }

    private static void WriteAttribute(Stream s, IppAttribute attr)
    {
        if (attr.Values.Count == 0)
        {
            // Out-of-band attribute (e.g. no-value): name with an empty value.
            s.WriteByte((byte)attr.Tag);
            WriteName(s, attr.Name);
            WriteValue(s, attr.Tag, null);
            return;
        }

        bool first = true;
        foreach (var value in attr.Values)
        {
            // First value carries the name; additional values use a zero-length name.
            var name = first ? attr.Name : "";
            if (value is IppCollection col)
            {
                WriteCollectionValue(s, name, col);
            }
            else
            {
                s.WriteByte((byte)attr.Tag);
                WriteName(s, name);
                WriteValue(s, attr.Tag, value);
            }
            first = false;
        }
    }

    /// <summary>
    /// RFC 8010 §3.1.6: begCollection (value empty) · per member: memberAttrName carrying the
    /// member's name as its value, then the member's value(s) with empty names · endCollection.
    /// </summary>
    private static void WriteCollectionValue(Stream s, string attrName, IppCollection col)
    {
        s.WriteByte((byte)IppTag.BegCollection);
        WriteName(s, attrName);
        WriteUInt16(s, 0); // begCollection value is empty

        foreach (var member in col.Members)
        {
            s.WriteByte((byte)IppTag.MemberAttrName);
            WriteUInt16(s, 0); // memberAttrName has an empty name…
            var nameBytes = Encoding.UTF8.GetBytes(member.Name);
            WriteUInt16(s, (ushort)nameBytes.Length); // …and carries the member name as its value
            s.Write(nameBytes);

            foreach (var v in member.Values)
            {
                if (v is IppCollection nested)
                {
                    WriteCollectionValue(s, "", nested);
                }
                else
                {
                    s.WriteByte((byte)member.Tag);
                    WriteUInt16(s, 0); // member values use empty names
                    WriteValue(s, member.Tag, v);
                }
            }
        }

        s.WriteByte((byte)IppTag.EndCollection);
        WriteUInt16(s, 0); // empty name
        WriteUInt16(s, 0); // empty value
    }

    private static void WriteName(Stream s, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        WriteUInt16(s, (ushort)bytes.Length);
        s.Write(bytes);
    }

    private static void WriteValue(Stream s, IppTag tag, object? value)
    {
        switch (tag)
        {
            case IppTag.Integer:
            case IppTag.Enum:
                WriteUInt16(s, 4);
                WriteInt32(s, Convert.ToInt32(value));
                break;

            case IppTag.Boolean:
                WriteUInt16(s, 1);
                s.WriteByte((byte)((value is bool b && b) ? 1 : 0));
                break;

            case IppTag.Resolution:
                var r = (IppResolution)value!;
                WriteUInt16(s, 9);
                WriteInt32(s, r.CrossFeed);
                WriteInt32(s, r.Feed);
                s.WriteByte(r.Units);
                break;

            case IppTag.RangeOfInteger:
                var range = (IppRange)value!;
                WriteUInt16(s, 8);
                WriteInt32(s, range.Lower);
                WriteInt32(s, range.Upper);
                break;

            case IppTag.NoValue:
            case IppTag.Unknown:
            case IppTag.Unsupported:
                WriteUInt16(s, 0);
                break;

            case IppTag.OctetString when value is byte[] raw:
                WriteUInt16(s, (ushort)raw.Length);
                s.Write(raw);
                break;

            default:
                // Character-string tags: keyword, uri, name, text, charset, mimeMediaType, …
                var str = Encoding.UTF8.GetBytes(value?.ToString() ?? "");
                WriteUInt16(s, (ushort)str.Length);
                s.Write(str);
                break;
        }
    }

    private static void WriteUInt16(Stream s, ushort v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, v);
        s.Write(b);
    }

    private static void WriteInt32(Stream s, int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, v);
        s.Write(b);
    }
}
