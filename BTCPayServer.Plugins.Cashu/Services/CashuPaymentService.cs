using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Data;
using BTCPayServer.Events;
using BTCPayServer.Lightning;
using BTCPayServer.Payments;
using BTCPayServer.Payments.Lightning;
using BTCPayServer.Plugins.Cashu.Payments;
using BTCPayServer.Services.Invoices;
using BTCPayServer.Services.Stores;
using DotNut;
using DotNut.Abstractions;
using NBitcoin;

namespace BTCPayServer.Plugins.Cashu.Services;

public class CashuPaymentService
{
    private const decimal SatsPerBitcoin = 100_000_000m;
    private readonly CashuPaymentHandler _cashuHandler;
    private readonly EventAggregator _eventAggregator;
    private readonly PaymentMethodHandlerDictionary _handlers;
    private readonly InvoiceRepository _invoiceRepository;
    private readonly PaymentService _paymentService;
    private readonly StoreRepository _storeRepository;

    public CashuPaymentService(
        CashuPaymentHandler cashuHandler,
        PaymentMethodHandlerDictionary handlers,
        StoreRepository storeRepository,
        InvoiceRepository invoiceRepository,
        PaymentService paymentService,
        EventAggregator eventAggregator)
    {
        _cashuHandler = cashuHandler;
        _handlers = handlers;
        _storeRepository = storeRepository;
        _invoiceRepository = invoiceRepository;
        _paymentService = paymentService;
        _eventAggregator = eventAggregator;
    }

    public async Task<CashuSubmitResult> AcceptToken(string invoiceId, string tokenString, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tokenString))
            return CashuSubmitResult.Failed("Missing Cashu token.");

        var invoice = await _invoiceRepository.GetInvoice(invoiceId);
        if (invoice is null)
            return CashuSubmitResult.Failed("Invoice not found.");

        var prompt = invoice.GetPaymentPrompt(CashuPaymentType.PaymentMethodId);
        if (prompt is null || !prompt.Activated)
            return CashuSubmitResult.Failed("Cashu is not available for this invoice.");

        var store = await _storeRepository.FindStore(invoice.StoreId);
        if (store is null)
            return CashuSubmitResult.Failed("Store not found.");

        var config = store.GetPaymentMethodConfig<CashuPaymentMethodConfig>(
            CashuPaymentType.PaymentMethodId,
            _handlers,
            true);
        if (config is null)
            return CashuSubmitResult.Failed("Cashu is not enabled for this store.");
        config.Normalize();

        CashuToken token;
        try
        {
            token = CashuTokenHelper.Decode(tokenString.Trim(), out _);
        }
        catch (Exception ex)
        {
            return CashuSubmitResult.Failed($"Invalid Cashu token: {ex.Message}");
        }

        var mint = GetSingleMint(token);
        if (mint is null)
            return CashuSubmitResult.Failed("Only single-mint Cashu tokens are supported.");

        try
        {
            mint = CashuPaymentMethodConfig.NormalizeMintUrl(mint);
        }
        catch (FormatException ex)
        {
            return CashuSubmitResult.Failed(ex.Message);
        }

        var wallet = Wallet.Create().WithMint(mint).WithKeysetSync(true, TimeSpan.FromMinutes(30));
        try
        {
            var keysetIds = (await wallet.GetKeysets(false, cancellationToken)).Select(k => k.Id).ToList();
            token = CashuTokenHelper.Decode(tokenString.Trim(), out _, keysetIds);
        }
        catch (Exception ex)
        {
            return CashuSubmitResult.Failed($"Could not read mint keysets: {ex.Message}");
        }

        var proofs = token.Tokens.Single().Proofs;
        var tokenAmountSats = proofs.Aggregate(0UL, (sum, proof) => checked(sum + proof.Amount));
        if (tokenAmountSats == 0)
            return CashuSubmitResult.Failed("Cashu token has no spendable amount.");

        var trustedMint = config.GetTrustedMintSet().Contains(mint);
        try
        {
            return trustedMint && config.HoldTrustedMintTokens
                ? await HoldTrustedMintToken(invoice, wallet, mint, proofs, tokenAmountSats, tokenString, cancellationToken)
                : await MeltTokenToLightning(invoice, store, wallet, mint, proofs, tokenAmountSats, tokenString, config, cancellationToken);
        }
        catch (Exception ex)
        {
            return CashuSubmitResult.Failed(ex.Message);
        }
    }

    private async Task<CashuSubmitResult> HoldTrustedMintToken(
        InvoiceEntity invoice,
        IWalletBuilder wallet,
        string mint,
        System.Collections.Generic.List<Proof> proofs,
        ulong tokenAmountSats,
        string originalToken,
        CancellationToken cancellationToken)
    {
        var swappedProofs = await wallet
            .Swap()
            .FromInputs(proofs)
            .WithDLEQVerification(false)
            .ProcessAsync(cancellationToken);
        var heldToken = new CashuToken
        {
            Unit = "sat",
            Tokens = [new CashuToken.Token(mint, swappedProofs)]
        }.Encode("B");

        var creditedSats = swappedProofs.Aggregate(0UL, (sum, proof) => checked(sum + proof.Amount));
        var data = new CashuPaymentData
        {
            Mint = mint,
            TokenAmountSats = tokenAmountSats,
            CreditedAmountSats = creditedSats,
            SettlementMode = "held-ecash",
            TokenHash = HashToken(originalToken),
            HeldToken = heldToken
        };
        return await AddPayment(invoice, creditedSats, data, mint, cancellationToken);
    }

    private async Task<CashuSubmitResult> MeltTokenToLightning(
        InvoiceEntity invoice,
        StoreData store,
        IWalletBuilder wallet,
        string mint,
        System.Collections.Generic.List<Proof> proofs,
        ulong tokenAmountSats,
        string originalToken,
        CashuPaymentMethodConfig config,
        CancellationToken cancellationToken)
    {
        if (!config.AutoMeltUntrustedMintTokens && !config.GetTrustedMintSet().Contains(mint))
            return CashuSubmitResult.Failed("This mint is not trusted by the store.");

        if (!_handlers.TryGetValue(PaymentTypes.LN.GetPaymentMethodId("BTC"), out var lnHandlerBase) ||
            lnHandlerBase is not LightningLikePaymentHandler lnHandler)
        {
            return CashuSubmitResult.Failed("BTC Lightning is not available on this BTCPay Server.");
        }

        var lnConfigToken = store.GetPaymentMethodConfig(lnHandler.PaymentMethodId, true);
        if (lnConfigToken is null)
            return CashuSubmitResult.Failed("The store needs a BTC Lightning node to auto-melt Cashu tokens.");

        var lnConfig = lnHandler.ParsePaymentMethodConfig(lnConfigToken);
        var lnClient = lnHandler.CreateLightningClient(lnConfig);

        ulong invoiceAmountSats = tokenAmountSats;
        DotNut.Abstractions.IMeltHandler<DotNut.ApiModels.PostMeltQuoteBolt11Response, System.Collections.Generic.List<Proof>>? meltHandler = null;
        DotNut.ApiModels.PostMeltQuoteBolt11Response? quote = null;
        LightningInvoice? lightningInvoice = null;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (invoiceAmountSats == 0)
                return CashuSubmitResult.Failed("Token amount is too small to cover mint Lightning fees.");

            lightningInvoice = await lnClient.CreateInvoice(
                new CreateInvoiceParams(
                    new LightMoney(invoiceAmountSats, LightMoneyUnit.Satoshi),
                    $"Cashu payment for BTCPay invoice {invoice.Id}",
                    TimeSpan.FromMinutes(15)),
                cancellationToken);

            meltHandler = await wallet
                .CreateMeltQuote()
                .WithInvoice(lightningInvoice.BOLT11)
                .WithUnit("sat")
                .ProcessAsyncBolt11(cancellationToken);
            quote = meltHandler.GetQuote();
            var feeReserve = checked((ulong)Math.Max(0, quote.FeeReserve));
            var required = checked(quote.Amount + feeReserve);
            if (required == tokenAmountSats)
                break;
            if (required < tokenAmountSats)
            {
                var nextAmount = checked(tokenAmountSats - feeReserve);
                if (nextAmount == invoiceAmountSats)
                    break;
                invoiceAmountSats = nextAmount;
                continue;
            }
            var deficit = required - tokenAmountSats;
            var next = quote.Amount > deficit ? quote.Amount - deficit : 0;
            if (next == invoiceAmountSats)
                return CashuSubmitResult.Failed($"Token does not cover the mint Lightning fee reserve of {feeReserve} sats.");
            invoiceAmountSats = next;
        }

        if (meltHandler is null || quote is null || lightningInvoice is null)
            return CashuSubmitResult.Failed("Could not create a Cashu melt quote.");

        var change = await meltHandler.Melt(proofs, cancellationToken);
        var changeToken = change.Count == 0
            ? null
            : new CashuToken
            {
                Unit = "sat",
                Tokens = [new CashuToken.Token(mint, change)]
            }.Encode("B");

        var data = new CashuPaymentData
        {
            Mint = mint,
            TokenAmountSats = tokenAmountSats,
            CreditedAmountSats = quote.Amount,
            SettlementMode = "melted-to-lightning",
            TokenHash = HashToken(originalToken),
            MeltPreimage = quote.PaymentPreimage,
            ChangeToken = changeToken
        };
        return await AddPayment(invoice, quote.Amount, data, mint, cancellationToken);
    }

    private async Task<CashuSubmitResult> AddPayment(
        InvoiceEntity invoice,
        ulong creditedSats,
        CashuPaymentData details,
        string mint,
        CancellationToken cancellationToken)
    {
        var paymentId = $"cashu-{details.TokenHash[..32]}";
        var paymentData = new PaymentData
        {
            Id = paymentId,
            Created = DateTimeOffset.UtcNow,
            Status = PaymentStatus.Settled,
            Currency = "BTC",
            Amount = creditedSats / SatsPerBitcoin
        }.Set(invoice, _cashuHandler, details);

        var payment = await _paymentService.AddPayment(paymentData, [details.TokenHash, mint]);
        if (payment is null)
            return CashuSubmitResult.Failed("This Cashu token has already been submitted.");

        var updatedInvoice = await _invoiceRepository.GetInvoice(invoice.Id);
        if (updatedInvoice is not null)
            _eventAggregator.Publish(new InvoiceEvent(updatedInvoice, InvoiceEvent.ReceivedPayment) { Payment = payment });

        return CashuSubmitResult.Success(creditedSats);
    }

    private static string? GetSingleMint(CashuToken token)
    {
        var mints = token.Tokens.Select(t => t.Mint).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return mints.Count == 1 && token.Tokens.Count == 1 ? mints[0] : null;
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim()))).ToLowerInvariant();
    }
}

public record CashuSubmitResult(bool Ok, string Message, ulong CreditedSats)
{
    public static CashuSubmitResult Success(ulong creditedSats) =>
        new(true, $"Received {creditedSats} sats.", creditedSats);

    public static CashuSubmitResult Failed(string message) => new(false, message, 0);
}
