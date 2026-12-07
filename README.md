# SMSVAR .NET SDK

Official .NET client for the [SMSVAR](https://smsvar.com) SMS verification API. Buy a one-time virtual number for WhatsApp, Telegram, Google and many other apps, read the SMS code and cancel or close the order from your code.

- No dependencies; .NET Standard 2.0, so it runs on .NET 5 to 11, .NET Framework 4.6.2+ and Unity
- Async methods with `CancellationToken`, immutable records, nullable annotations
- One exception type with stable error codes
- Test mode: try every call for free with the key `sandbox`

## Install

Run these in your project folder: the first clones the client next to it, the second adds a project reference.

```bash
git clone --branch v1.0.0 https://github.com/smsvar/smsvar-dotnet ../smsvar-dotnet
dotnet add reference ../smsvar-dotnet/src/Smsvar/Smsvar.csproj
```

## Quick start

```csharp
using Smsvar;

using var client = new SmsvarClient(Environment.GetEnvironmentVariable("SMSVAR_API_KEY"));   // Profile page of the panel

// 1. Find the platform and a country
var whatsapp = (await client.ListPlatformsAsync()).First(p => p.Name == "Whatsapp");
var offer = (await client.ListCountriesAsync(whatsapp.Id)).First(o => o.Recommended == 1);

// 2. Buy the number; nothing is charged if the live price is above MaxPrice
var order = await client.BuyNumberAsync(offer.ServiceId, new BuyOptions { MaxPrice = offer.Price });
Console.WriteLine("Number: " + order.PhoneNumber);

// 3. Wait for the code, then close the order
var sms = await client.WaitForSmsAsync(order.OrderId);
Console.WriteLine("Code: " + sms.Code);
await client.FinishOrderAsync(order.OrderId);
```

Create one `SmsvarClient` and reuse it; it is safe for concurrent use. With `IHttpClientFactory`, pass your `HttpClient` in `SmsvarClientOptions.HttpClient`.

## Test mode

```csharp
using var client = SmsvarClient.Sandbox();                 // same as new SmsvarClient("sandbox")
var order = await client.BuyNumberAsync(1146);             // fictional number, no charge
var sms = await client.WaitForSmsAsync(order.OrderId);     // code arrives after about 15 seconds
```

Test mode uses the real catalog and the same rules and response shapes as live orders, but no account, balance or real number. `ListOrdersAsync` returns sample orders; orders bought in test mode are not listed. Set `BuyOptions.Scenario` for the other outcomes:

| `Scenario` | Result |
| --- | --- |
| `no_sms` | No code arrives; the order can be cancelled 2 to 10 minutes after purchase and expires at 20 minutes. |
| `no_numbers` | `no_numbers` error |
| `no_balance` | `insufficient_balance` error |
| `price_changed` | `price_changed` error with `NewPrice` |

## Methods

| Method | API endpoint | Returns |
| --- | --- | --- |
| `ListPlatformsAsync()` | `getCategories` | `IReadOnlyList<Platform>` |
| `ListCountriesAsync(platformId)` | `getServicesLive/{id}` | `IReadOnlyList<CountryOffer>` with live price and stock |
| `GetPriceAsync(serviceId)` | `getServiceDetails/{id}` | `ServicePrice` |
| `GetPriceOptionsAsync(serviceId)` | `getServiceOffers/{id}` | `PriceOptions` |
| `GetBalanceAsync()` | `getBalance` | `AccountBalance` |
| `BuyNumberAsync(serviceId, options)` | `getNumber/{id}` | `Order` |
| `GetSmsAsync(orderId)` | `getMessage/{id}` | `Sms` |
| `WaitForSmsAsync(orderId, timeout, interval)` | polls `getMessage` | `Sms` |
| `RequestAnotherSmsAsync(orderId)` | `requestAnotherSms/{id}` | `Task` |
| `FinishOrderAsync(orderId)` | `finishActivation/{id}` | `Task` |
| `CancelOrderAsync(orderId)` | `cancelNumber/{id}` | `Task` |
| `ListOrdersAsync(limit, offset)` | `getActivations` | `IReadOnlyList<OrderInfo>` |

Every method takes an optional `CancellationToken`. Catalog methods work without an API key. Prices are `decimal` Turkish lira (TRY). Phone numbers include the country code without `+`. Order ids are `long`.

## Errors

Every failure throws `SmsvarException`. Branch on `Code` (constants in `SmsvarErrorCodes`); `Message` follows `Lang`.

```csharp
try
{
    var order = await client.BuyNumberAsync(1146, new BuyOptions { MaxPrice = 30 });
}
catch (SmsvarException e) when (e.Code == SmsvarErrorCodes.PriceChanged)
{
    Console.WriteLine("New price: " + e.NewPrice);   // buy again with MaxPrice = e.NewPrice to accept it
}
catch (SmsvarException e) when (e.Code == SmsvarErrorCodes.InsufficientBalance)
{
    Console.WriteLine($"Price {e.Price}, balance {e.Balance}");
}
```

`HttpStatus` and `Response` give the HTTP status and the raw JSON body. Cancelling your `CancellationToken` throws `OperationCanceledException` as usual.

| Code | Meaning |
| --- | --- |
| `invalid_api_key` | Wrong or reset API key |
| `account_restricted` | The account is restricted (HTTP 403); contact support |
| `service_not_found` | Unknown service id |
| `no_numbers` | No numbers in stock for this offer right now |
| `price_changed` | Live price is above `MaxPrice`; nothing was charged (`NewPrice`) |
| `tier_unavailable` | The price tier is no longer available |
| `insufficient_balance` | Balance is lower than the price (`Price`, `Balance`) |
| `order_not_found` | No such order in this account |
| `cancel_too_early` | Cancelling opens 2 minutes after purchase (`RetryAfter`) |
| `cancel_window_closed` | 10 minutes have passed; an order without a code is refunded when it expires |
| `already_completed` | The code has arrived; the order cannot be cancelled |
| `already_cancelled` | The order is already cancelled |
| `finish_not_allowed` | Only orders with a code can be finished |
| `repeat_not_available` | Another SMS cannot be requested for this order |
| `order_expired` | The order has expired |
| `temporarily_unavailable`, `internal_error` | Try again in a few minutes |
| `timeout`, `order_cancelled` | Thrown by `WaitForSmsAsync` |
| `network_error`, `invalid_response` | The API could not be reached or did not answer with JSON |

## Order rules

- An order lasts 20 minutes. If no code arrives, it is cancelled automatically and the price is refunded to your SMSVAR balance.
- An order without a code can be cancelled from 2 to 10 minutes after purchase.
- An order that has received a code cannot be cancelled. While it is active you can request one more SMS for free.
- Refunds go to the SMSVAR balance only.
- `GetSmsAsync` asks the provider at most every 5 seconds; poll every 5 to 10 seconds.
- `BuyNumberAsync`, `CancelOrderAsync`, `FinishOrderAsync` and `RequestAnotherSmsAsync` are never retried automatically. If `BuyNumberAsync` times out, check `ListOrdersAsync()` before buying again.

## Options

```csharp
new SmsvarClient("YOUR_API_KEY", new SmsvarClientOptions
{
    Lang = "en",                          // message language: tr, en, zh, pt, es
    Timeout = TimeSpan.FromSeconds(30),   // per request
    MaxRetries = 2,                       // for read-only calls on network errors, HTTP 429 and 5xx
    UserAgent = "my-app/1.0",             // sent before smsvar-dotnet/x.y.z
    HttpClient = null,                    // your own HttpClient; it is not disposed by the client
});
```

Keep the API key on the server; anyone who sees it can spend your balance.

## Development

```bash
dotnet run --project tests/Smsvar.Tests   # starts tests/Smsvar.Tests/mock_server.py automatically (needs python3)
dotnet pack src/Smsvar -c Release
```

## Links

- API documentation: https://smsvar.com/en/sms-verification-api
- MCP server for AI assistants: https://smsvar.com/mcp
- OpenAPI: https://smsvar.com/openapi.json
- Support: https://smsvar.com/en/contact

## Türkçe

SMSVAR SMS onay API'sinin resmi .NET kütüphanesi. Kurulum için yukarıdaki Install bölümüne bakın, belge: https://smsvar.com/sms-onay-api. Ücretsiz denemek için anahtar yerine `sandbox` yazın.

## License

MIT © IRODEV LTD
