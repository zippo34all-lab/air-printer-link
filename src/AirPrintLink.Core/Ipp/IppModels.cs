namespace AirPrintLink.Core.Ipp;

/// <summary>An IPP resolution value (9 bytes on the wire: xres, yres, units).</summary>
public readonly record struct IppResolution(int CrossFeed, int Feed, byte Units = 3) // 3 = dots-per-inch
{
    public static IppResolution Dpi(int dpi) => new(dpi, dpi, 3);
}

/// <summary>An IPP rangeOfInteger value (8 bytes on the wire).</summary>
public readonly record struct IppRange(int Lower, int Upper);

/// <summary>
/// An IPP collection value (RFC 8010 begCollection…endCollection). Members are ordered,
/// typed attributes; nested collections are members whose value is another collection.
/// iOS requires collection-valued attributes such as media-col-default / media-size-supported.
/// </summary>
public sealed class IppCollection
{
    public List<IppAttribute> Members { get; } = new();

    public IppCollection Add(IppTag tag, string name, params object[] values)
    {
        Members.Add(new IppAttribute(tag, name, values));
        return this;
    }

    public IppAttribute? Get(string name) =>
        Members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A single IPP attribute: a tag, a name, and one or more values.</summary>
public sealed class IppAttribute
{
    public IppTag Tag { get; }
    public string Name { get; }
    public List<object> Values { get; } = new();

    public IppAttribute(IppTag tag, string name) { Tag = tag; Name = name; }

    public IppAttribute(IppTag tag, string name, params object[] values) : this(tag, name)
        => Values.AddRange(values);

    public object? First => Values.Count > 0 ? Values[0] : null;
    public string? AsString => First as string;
    public int? AsInt => First is int i ? i : null;

    public IEnumerable<string> AsStrings => Values.OfType<string>();
}

/// <summary>An IPP attribute group, introduced by a delimiter tag.</summary>
public sealed class IppAttributeGroup
{
    public IppTag DelimiterTag { get; }
    public List<IppAttribute> Attributes { get; } = new();

    public IppAttributeGroup(IppTag delimiterTag) => DelimiterTag = delimiterTag;

    public IppAttribute? Get(string name) =>
        Attributes.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

    public IppAttribute Add(IppAttribute attr)
    {
        Attributes.Add(attr);
        return attr;
    }

    public IppAttribute Add(IppTag tag, string name, params object[] values) => Add(new IppAttribute(tag, name, values));
}

/// <summary>Common header + attribute groups shared by IPP requests and responses.</summary>
public abstract class IppMessage
{
    public byte VersionMajor { get; set; } = 2;
    public byte VersionMinor { get; set; } = 0;
    public int RequestId { get; set; } = 1;
    public List<IppAttributeGroup> Groups { get; } = new();

    public IppAttributeGroup? GroupOf(IppTag delimiter) =>
        Groups.FirstOrDefault(g => g.DelimiterTag == delimiter);

    /// <summary>Finds an attribute by name across all groups.</summary>
    public IppAttribute? Find(string name)
    {
        foreach (var g in Groups)
        {
            var a = g.Get(name);
            if (a is not null) return a;
        }
        return null;
    }

    public IppAttributeGroup AddGroup(IppTag delimiter)
    {
        var g = new IppAttributeGroup(delimiter);
        Groups.Add(g);
        return g;
    }
}

/// <summary>A parsed IPP request. The document payload (if any) follows the attributes.</summary>
public sealed class IppRequest : IppMessage
{
    public IppOperation Operation { get; set; }
}

/// <summary>An IPP response to be serialized back to the client.</summary>
public sealed class IppResponse : IppMessage
{
    public IppStatus Status { get; set; } = IppStatus.SuccessfulOk;

    public IppResponse() { }

    public IppResponse(IppRequest request, IppStatus status = IppStatus.SuccessfulOk)
    {
        Status = status;
        VersionMajor = request.VersionMajor;
        VersionMinor = request.VersionMinor;
        RequestId = request.RequestId;
    }
}
