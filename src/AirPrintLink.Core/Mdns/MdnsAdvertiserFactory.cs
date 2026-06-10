using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Mdns;

/// <summary>Chooses an <see cref="IMdnsAdvertiser"/> based on the configured mechanism.</summary>
public static class MdnsAdvertiserFactory
{
    public const string Managed = "Managed";
    public const string Bonjour = "Bonjour";

    public static IMdnsAdvertiser Create(string mechanism, ILogger? log = null) =>
        string.Equals(mechanism, Bonjour, StringComparison.OrdinalIgnoreCase)
            ? new BonjourMdnsAdvertiser(log)
            : new MakaretuMdnsAdvertiser(log);
}
