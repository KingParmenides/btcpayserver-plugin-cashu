using BTCPayServer.Abstractions.Contracts;
using BTCPayServer.Abstractions.Models;
using BTCPayServer.Abstractions.Services;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Cashu.Payments;
using BTCPayServer.Plugins.Cashu.Services;
using BTCPayServer.Plugins.Translations;
using Microsoft.Extensions.DependencyInjection;

namespace BTCPayServer.Plugins.Cashu;

public class Plugin : BaseBTCPayServerPlugin
{
    public override IBTCPayServerPlugin.PluginDependency[] Dependencies { get; } =
    {
        new IBTCPayServerPlugin.PluginDependency { Identifier = nameof(BTCPayServer), Condition = ">=2.3.7" }
    };

    public override void Execute(IServiceCollection services)
    {
        services.AddDefaultPrettyName(CashuPaymentType.Instance.GetPaymentMethodId("BTC"), "Cashu");
        services.AddSingleton<CashuPaymentHandler>();
        services.AddSingleton<IPaymentMethodHandler>(provider => provider.GetRequiredService<CashuPaymentHandler>());
        services.AddSingleton<ICheckoutModelExtension, CashuCheckoutModelExtension>();
        services.AddSingleton<CashuPaymentService>();
        services.AddUIExtension("store-integrations-nav", "CashuNav");
        services.AddUIExtension("checkout-end", "CashuMethodCheckout");
        services.AddUIExtension("store-invoices-payments", "ViewCashuPaymentData");
    }
}
