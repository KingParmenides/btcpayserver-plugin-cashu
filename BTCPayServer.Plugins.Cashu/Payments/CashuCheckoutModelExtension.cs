using BTCPayServer.Models.InvoicingModels;
using BTCPayServer.Payments;
using BTCPayServer.Payments.Bitcoin;
using BTCPayServer.Services;
using Microsoft.AspNetCore.Mvc.Routing;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Cashu.Payments;

public class CashuCheckoutModelExtension : ICheckoutModelExtension
{
    public const string CheckoutBodyComponentName = "cashu-method-checkout";
    private readonly DisplayFormatter _displayFormatter;

    public CashuCheckoutModelExtension(DisplayFormatter displayFormatter)
    {
        _displayFormatter = displayFormatter;
    }

    public PaymentMethodId PaymentMethodId => CashuPaymentType.PaymentMethodId;
    public string Image => "/Resources/img/cashu.svg";
    public string Badge => "Cashu";

    public void ModifyCheckoutModel(CheckoutModelContext context)
    {
        context.Model.CheckoutBodyComponentName = CheckoutBodyComponentName;
        BitcoinCheckoutModelExtension.PreparePaymentModelForAmountInSats(context.Model, context.Prompt.Rate, _displayFormatter);
        context.Model.AdditionalData["cashuSubmitUrl"] =
            JToken.FromObject(context.UrlHelper.Action(new UrlActionContext
            {
                Action = "Submit",
                Controller = "UICashu",
                Values = new { invoiceId = context.InvoiceEntity.Id }
            }) ?? string.Empty);
    }
}
