using System.Buffers.Binary;
using System.Text;

namespace AirPrintLink.Core.Ipp;

/// <summary>Parses an IPP request (RFC 8010 binary encoding) from a byte buffer.</summary>
public static class IppReader
{
    /// <summary>
    /// Parses the IPP header and attribute groups. <paramref name="documentOffset"/> receives the
    /// index just past the end-of-attributes tag, where the document payload begins.
    /// </summary>
    public static IppRequest Parse(ReadOnlySpan<byte> data, out int documentOffset)
    {
        if (data.Length < 8)
            throw new IppParseException("IPP message shorter than the 8-byte header.");

        var req = new IppRequest
        {
            VersionMajor = data[0],
            VersionMinor = data[1],
            Operation = (IppOperation)BinaryPrimitives.ReadInt16BigEndian(data.Slice(2, 2)),
            RequestId = BinaryPrimitives.ReadInt32BigEndian(data.Slice(4, 4)),
        };

        int pos = 8;
        IppAttributeGroup? group = null;
        IppAttribute? last = null;
        var colStack = new Stack<CollectionFrame>();

        while (pos < data.Length)
        {
            var tag = (IppTag)data[pos++];

            if (tag == IppTag.EndOfAttributes)
                break;

            if ((byte)tag < 0x10)
            {
                // Delimiter tag: start a new attribute group.
                group = new IppAttributeGroup(tag);
                req.Groups.Add(group);
                last = null;
                colStack.Clear();
                continue;
            }

            // Value tag: name-length (2) + name + value-length (2) + value.
            var nameLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            pos += 2;
            var name = nameLen > 0 ? Encoding.UTF8.GetString(data.Slice(pos, nameLen)) : "";
            pos += nameLen;
            var valueLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            pos += 2;
            var valueBytes = data.Slice(pos, valueLen);
            pos += valueLen;

            // Collection structure tags (RFC 8010 §3.1.6).
            if (tag == IppTag.BegCollection)
            {
                var newCol = new IppCollection();
                if (colStack.Count == 0)
                {
                    if (nameLen > 0)
                    {
                        last = new IppAttribute(tag, name);
                        last.Values.Add(newCol);
                        group?.Add(last);
                    }
                    else
                    {
                        last?.Values.Add(newCol); // additional value of a 1setOf collection
                    }
                }
                else
                {
                    AddCollectionValue(colStack.Peek(), IppTag.BegCollection, newCol);
                }
                colStack.Push(new CollectionFrame(newCol));
                continue;
            }
            if (tag == IppTag.EndCollection)
            {
                if (colStack.Count > 0) colStack.Pop();
                continue;
            }
            if (tag == IppTag.MemberAttrName && colStack.Count > 0)
            {
                // The member's name travels in the VALUE field.
                var frame = colStack.Peek();
                frame.PendingName = Encoding.UTF8.GetString(valueBytes);
                frame.Member = null;
                continue;
            }

            var value = DecodeValue(tag, valueBytes);

            if (colStack.Count > 0)
            {
                // A member value inside a collection (names are empty here).
                if (value is not null) AddCollectionValue(colStack.Peek(), tag, value);
                continue;
            }

            if (nameLen > 0)
            {
                // New attribute.
                last = new IppAttribute(tag, name);
                if (value is not null) last.Values.Add(value);
                group?.Add(last);
            }
            else
            {
                // Additional value for the previous attribute (multi-valued).
                if (value is not null) last?.Values.Add(value);
            }
        }

        documentOffset = pos;
        return req;
    }

    private sealed class CollectionFrame
    {
        public IppCollection Col { get; }
        public string? PendingName;
        public IppAttribute? Member;
        public CollectionFrame(IppCollection col) => Col = col;
    }

    /// <summary>Appends a value to the current member of <paramref name="frame"/>, starting a new member if one is pending.</summary>
    private static void AddCollectionValue(CollectionFrame frame, IppTag tag, object value)
    {
        if (frame.PendingName is not null)
        {
            frame.Member = new IppAttribute(tag, frame.PendingName);
            frame.Member.Values.Add(value);
            frame.Col.Members.Add(frame.Member);
            frame.PendingName = null;
        }
        else
        {
            frame.Member?.Values.Add(value);
        }
    }

    private static object? DecodeValue(IppTag tag, ReadOnlySpan<byte> v) => tag switch
    {
        IppTag.Integer or IppTag.Enum when v.Length == 4 => BinaryPrimitives.ReadInt32BigEndian(v),
        IppTag.Boolean when v.Length == 1 => v[0] != 0,
        IppTag.Resolution when v.Length == 9 => new IppResolution(
            BinaryPrimitives.ReadInt32BigEndian(v.Slice(0, 4)),
            BinaryPrimitives.ReadInt32BigEndian(v.Slice(4, 4)),
            v[8]),
        IppTag.RangeOfInteger when v.Length == 8 => new IppRange(
            BinaryPrimitives.ReadInt32BigEndian(v.Slice(0, 4)),
            BinaryPrimitives.ReadInt32BigEndian(v.Slice(4, 4))),
        IppTag.NoValue or IppTag.Unknown or IppTag.Unsupported => null,
        IppTag.BegCollection or IppTag.EndCollection => null,
        IppTag.OctetString or IppTag.DateTime => v.ToArray(),
        // All character-string tags (keyword, uri, name, text, charset, mimeMediaType, …).
        _ => Encoding.UTF8.GetString(v),
    };
}

/// <summary>Thrown when an IPP message cannot be parsed.</summary>
public sealed class IppParseException : Exception
{
    public IppParseException(string message) : base(message) { }
}
