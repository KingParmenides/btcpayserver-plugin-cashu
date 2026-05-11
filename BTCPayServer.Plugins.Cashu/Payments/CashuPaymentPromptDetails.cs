namespace BTCPayServer.Plugins.Cashu.Payments;

public class CashuPaymentPromptDetails
{
    public string Unit { get; set; } = "sat";
    public bool HoldTrustedMintTokens { get; set; }
    public bool AutoMeltUntrustedMintTokens { get; set; }
    public string[] TrustedMints { get; set; } = [];
}
