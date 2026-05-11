using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Abstractions.Constants;
using BTCPayServer.Client;
using BTCPayServer.Data;
using BTCPayServer.Plugins.Cashu.Payments;
using BTCPayServer.Plugins.Cashu.Services;
using BTCPayServer.Services.Stores;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BTCPayServer.Plugins.Cashu.Controllers;

[Route("~/plugins/cashu")]
public class UICashuController : Controller
{
    private readonly CashuPaymentHandler _cashuHandler;
    private readonly CashuPaymentService _cashuPaymentService;
    private readonly StoreRepository _storeRepository;

    public UICashuController(
        CashuPaymentHandler cashuHandler,
        CashuPaymentService cashuPaymentService,
        StoreRepository storeRepository)
    {
        _cashuHandler = cashuHandler;
        _cashuPaymentService = cashuPaymentService;
        _storeRepository = storeRepository;
    }

    [Authorize(AuthenticationSchemes = AuthenticationSchemes.Cookie, Policy = Policies.CanViewStoreSettings)]
    [HttpGet("{storeId}")]
    public async Task<IActionResult> Settings(string storeId)
    {
        var store = await _storeRepository.FindStore(storeId, User, true);
        if (store is null)
            return NotFound();
        return View(ToViewModel(store));
    }

    [Authorize(AuthenticationSchemes = AuthenticationSchemes.Cookie, Policy = Policies.CanModifyStoreSettings)]
    [ValidateAntiForgeryToken]
    [HttpPost("{storeId}")]
    public async Task<IActionResult> Settings(string storeId, CashuSettingsViewModel model)
    {
        var store = await _storeRepository.FindStore(storeId, User, true);
        if (store is null)
            return NotFound();

        var trustedMints = Array.Empty<string>();
        try
        {
            trustedMints = (model.TrustedMints ?? string.Empty)
                .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(CashuPaymentMethodConfig.NormalizeMintUrl)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (FormatException ex)
        {
            ModelState.AddModelError(nameof(model.TrustedMints), ex.Message);
        }

        if (model.Enabled && !model.HoldTrustedMintTokens && !model.AutoMeltUntrustedMintTokens)
        {
            ModelState.AddModelError(nameof(model.AutoMeltUntrustedMintTokens),
                "Enable holding trusted mint tokens, automatic melting, or both.");
        }

        if (!ModelState.IsValid)
            return View(model);

        var config = new CashuPaymentMethodConfig
        {
            TrustedMints = trustedMints,
            HoldTrustedMintTokens = model.HoldTrustedMintTokens,
            AutoMeltUntrustedMintTokens = model.AutoMeltUntrustedMintTokens
        };
        store.SetPaymentMethodConfig(_cashuHandler, model.Enabled ? config : null);
        var blob = store.GetStoreBlob();
        blob.SetExcluded(CashuPaymentType.PaymentMethodId, !model.Enabled);
        store.SetStoreBlob(blob);
        await _storeRepository.UpdateStore(store);

        TempData[WellKnownTempData.SuccessMessage] = "Cashu settings updated";
        return RedirectToAction(nameof(Settings), new { storeId });
    }

    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [HttpPost("invoices/{invoiceId}/submit")]
    public async Task<IActionResult> Submit(string invoiceId, [FromBody] CashuSubmitViewModel model, CancellationToken cancellationToken)
    {
        var result = await _cashuPaymentService.AcceptToken(invoiceId, model.Token ?? string.Empty, cancellationToken);
        if (!result.Ok)
            return BadRequest(new { error = result.Message });
        return Ok(new { message = result.Message, creditedSats = result.CreditedSats });
    }

    private CashuSettingsViewModel ToViewModel(StoreData store)
    {
        var config = store.GetPaymentMethodConfig(CashuPaymentType.PaymentMethodId) is { } raw
            ? _cashuHandler.ParsePaymentMethodConfig(raw)
            : new CashuPaymentMethodConfig();
        var enabled = store.GetPaymentMethodConfig(CashuPaymentType.PaymentMethodId, true) is not null;
        return new CashuSettingsViewModel
        {
            StoreId = store.Id,
            Enabled = enabled,
            TrustedMints = string.Join(Environment.NewLine, config.TrustedMints),
            HoldTrustedMintTokens = config.HoldTrustedMintTokens,
            AutoMeltUntrustedMintTokens = config.AutoMeltUntrustedMintTokens
        };
    }
}

public class CashuSettingsViewModel
{
    public string StoreId { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public string TrustedMints { get; set; } = string.Empty;
    public bool HoldTrustedMintTokens { get; set; } = true;
    public bool AutoMeltUntrustedMintTokens { get; set; } = true;
}

public class CashuSubmitViewModel
{
    public string? Token { get; set; }
}
