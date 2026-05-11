namespace BTCPayServer.Plugins.Cashu.Payments;

public class CashuPaymentData
{
    public string Mint { get; set; } = string.Empty;
    public ulong TokenAmountSats { get; set; }
    public ulong CreditedAmountSats { get; set; }
    public string SettlementMode { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public string? MeltPreimage { get; set; }
    public string? HeldToken { get; set; }
    public string? ChangeToken { get; set; }
}
