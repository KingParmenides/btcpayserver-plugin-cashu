using System;
using System.Threading.Tasks;
using BTCPayServer.Client.Models;
using BTCPayServer.Data;
using BTCPayServer.Logging;
using BTCPayServer.Payments;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Cashu.Payments;

public class CashuPaymentHandler : IPaymentMethodHandler
{
    public JsonSerializer Serializer { get; } = JsonSerializer.CreateDefault(new JsonSerializerSettings
    {
        NullValueHandling = NullValueHandling.Ignore
    });

    public PaymentMethodId PaymentMethodId => CashuPaymentType.PaymentMethodId;

    public Task BeforeFetchingRates(PaymentMethodContext context)
    {
        context.Prompt.Currency = "BTC";
        context.Prompt.Divisibility = 8;
        context.Prompt.RateDivisibility = 8;
        context.Prompt.PaymentMethodFee = 0m;
        return Task.CompletedTask;
    }

    public Task ConfigurePrompt(PaymentMethodContext context)
    {
        var config = ParsePaymentMethodConfig(context.PaymentMethodConfig);
        context.Prompt.Destination = string.Empty;
        context.Prompt.Details = JObject.FromObject(new CashuPaymentPromptDetails
        {
            Unit = "sat",
            TrustedMints = config.TrustedMints,
            HoldTrustedMintTokens = config.HoldTrustedMintTokens,
            AutoMeltUntrustedMintTokens = config.AutoMeltUntrustedMintTokens
        }, Serializer);
        return Task.CompletedTask;
    }

    public CashuPaymentMethodConfig ParsePaymentMethodConfig(JToken config)
    {
        var result = config.ToObject<CashuPaymentMethodConfig>(Serializer) ??
                     throw new FormatException($"Invalid {nameof(CashuPaymentMethodConfig)}");
        result.Normalize();
        return result;
    }

    object IPaymentMethodHandler.ParsePaymentMethodConfig(JToken config)
    {
        return ParsePaymentMethodConfig(config);
    }

    public CashuPaymentPromptDetails ParsePaymentPromptDetails(JToken details)
    {
        return details.ToObject<CashuPaymentPromptDetails>(Serializer) ??
               throw new FormatException($"Invalid {nameof(CashuPaymentPromptDetails)}");
    }

    object IPaymentMethodHandler.ParsePaymentPromptDetails(JToken details)
    {
        return ParsePaymentPromptDetails(details);
    }

    public CashuPaymentData ParsePaymentDetails(JToken details)
    {
        return details.ToObject<CashuPaymentData>(Serializer) ??
               throw new FormatException($"Invalid {nameof(CashuPaymentData)}");
    }

    object IPaymentMethodHandler.ParsePaymentDetails(JToken details)
    {
        return ParsePaymentDetails(details);
    }

    public void StripDetailsForNonOwner(object details)
    {
        if (details is not CashuPaymentData cashuPaymentData)
            return;
        cashuPaymentData.HeldToken = null;
        cashuPaymentData.ChangeToken = null;
    }

    public Task ValidatePaymentMethodConfig(PaymentMethodConfigValidationContext validationContext)
    {
        try
        {
            var config = ParsePaymentMethodConfig(validationContext.Config);
            if (!config.HoldTrustedMintTokens && !config.AutoMeltUntrustedMintTokens)
            {
                validationContext.ModelState.AddModelError(nameof(config.AutoMeltUntrustedMintTokens),
                    "Enable holding trusted mint tokens, automatic melting, or both.");
            }
            validationContext.Config = JObject.FromObject(config, Serializer);
        }
        catch (FormatException ex)
        {
            validationContext.ModelState.AddModelError(nameof(CashuPaymentMethodConfig.TrustedMints), ex.Message);
        }
        return Task.CompletedTask;
    }
}
