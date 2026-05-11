# BTCPay Server Cashu Plugin

Accept [Cashu](https://cashu.space/) ecash tokens on BTCPay Server invoices.

## Features

- Adds a `BTC-CASHU` payment method to BTCPay invoices.
- Lets customers paste a Cashu token directly on checkout.
- Redeems trusted-mint tokens with a Cashu swap and stores the refreshed token on the BTCPay payment record.
- Automatically melts untrusted-mint tokens to the store's BTC Lightning node when enabled.
- Lets store owners whitelist trusted mints from store settings.

## Configuration

Open `Store settings -> Integrations -> Cashu`, enable the payment method, and add one trusted mint URL per line.

Stores that enable automatic melting must also have a BTC Lightning payment method configured, because the plugin creates a Lightning invoice and asks the Cashu mint to melt the submitted token into that invoice.

## Build

```bash
dotnet restore BTCPayServer.Plugins.Cashu/BTCPayServer.Plugins.Cashu.csproj
dotnet build BTCPayServer.Plugins.Cashu/BTCPayServer.Plugins.Cashu.csproj
```
