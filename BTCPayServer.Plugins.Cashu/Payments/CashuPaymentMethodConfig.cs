using System;
using System.Collections.Generic;
using System.Linq;

namespace BTCPayServer.Plugins.Cashu.Payments;

public class CashuPaymentMethodConfig
{
    public string[] TrustedMints { get; set; } = [];
    public bool HoldTrustedMintTokens { get; set; } = true;
    public bool AutoMeltUntrustedMintTokens { get; set; } = true;

    public static string NormalizeMintUrl(string mint)
    {
        mint = (mint ?? string.Empty).Trim().TrimEnd('/');
        if (!Uri.TryCreate(mint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new FormatException($"Invalid mint URL: {mint}");
        }
        return uri.ToString().TrimEnd('/');
    }

    public HashSet<string> GetTrustedMintSet()
    {
        return TrustedMints
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(NormalizeMintUrl)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public void Normalize()
    {
        TrustedMints = GetTrustedMintSet().OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
