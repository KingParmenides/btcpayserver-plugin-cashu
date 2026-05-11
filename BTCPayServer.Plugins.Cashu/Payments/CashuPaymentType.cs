using BTCPayServer.Payments;

namespace BTCPayServer.Plugins.Cashu.Payments;

public static class CashuPaymentType
{
    public static readonly PaymentType Instance = new("CASHU");
    public static PaymentMethodId PaymentMethodId { get; } = Instance.GetPaymentMethodId("BTC");
}
