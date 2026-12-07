// Tests against the mock API (mock_server.py, started automatically; needs python3).
//     dotnet run --project tests/Smsvar.Tests
// Set SMSVAR_MOCK_URL (for example http://127.0.0.1:8787/api/) to use a running mock instead.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Smsvar;

var baseUrl = Environment.GetEnvironmentVariable("SMSVAR_MOCK_URL") ?? "";
Process? server = null;
using var http = new HttpClient();
if (baseUrl == "")
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    server = Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("PYTHON") ?? "python3",
        new[] { Path.Combine(AppContext.BaseDirectory, "mock_server.py"), port.ToString() })
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    })!;
    baseUrl = $"http://127.0.0.1:{port}/api/";
    var ready = false;
    for (var i = 0; i < 100 && !ready; i++)
    {
        try
        {
            await http.GetStringAsync(baseUrl + "getCategories");
            ready = true;
        }
        catch (HttpRequestException)
        {
            await Task.Delay(50);
        }
    }
    if (!ready)
    {
        server.Kill();
        Console.Error.WriteLine("mock server did not start");
        return 1;
    }
}

SmsvarClient Client(string? key = "TESTKEY", Action<SmsvarClientOptions>? configure = null)
{
    var options = new SmsvarClientOptions { BaseUrl = baseUrl };
    configure?.Invoke(options);
    return new SmsvarClient(key, options);
}

async Task<JsonElement> LastRequest() =>
    JsonDocument.Parse(await http.GetStringAsync(baseUrl.Substring(0, baseUrl.Length - 4) + "__last")).RootElement;

void Same(object? expected, object? actual, string label = "")
{
    if (!Equals(expected, actual))
    {
        throw new Exception($"{label}expected {expected ?? "null"}, got {actual ?? "null"}");
    }
}

async Task<SmsvarException> Fails(string code, Func<Task> action)
{
    try
    {
        await action();
    }
    catch (SmsvarException e)
    {
        Same(code, e.Code, e.Message + ": ");
        return e;
    }
    throw new Exception("expected error " + code);
}

var tests = new List<(string Name, Func<Task> Run)>
{
    ("platforms", async () =>
    {
        Same(new Platform(3, "Whatsapp"), (await Client(null).ListPlatformsAsync())[0]);
    }),
    ("countries", async () =>
    {
        var offers = await Client(null).ListCountriesAsync(3);
        Same(4, offers.Count);
        Same(new CountryOffer(1146, "Indonesia", 27.26m, 1520, 1, "ID"), offers.Single(o => o.Recommended == 1));
        Same(new CountryOffer(5000, "Kenya", 20.1m, 40, null, null), offers.Single(o => o.Country == "Kenya"));
        Same(0, (await Client(null).ListCountriesAsync(99)).Count);
    }),
    ("price and options", async () =>
    {
        Same(new ServicePrice(1146, 27.26m, 1520), await Client(null).GetPriceAsync(1146));
        await Fails(SmsvarErrorCodes.ServiceNotFound, () => Client(null).GetPriceAsync(424242));
        var options = await Client().GetPriceOptionsAsync(1146);
        Same(27.26m, options.AutoPrice);
        Same("0.1,0.25", string.Join(",", options.Tiers.Select(t => t.Tier.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        Same(new PriceTier(0.25m, 43.62m, 20), options.Tiers[1]);
    }),
    ("balance", async () =>
    {
        Same(new AccountBalance(250m, 1240.5m), await Client().GetBalanceAsync());
    }),
    ("invalid key", async () =>
    {
        await Fails(SmsvarErrorCodes.InvalidApiKey, () => Client("WRONG").GetBalanceAsync());
        await Fails(SmsvarErrorCodes.InvalidApiKey, () => Client("WRONG").ListOrdersAsync());
        await Fails(SmsvarErrorCodes.InvalidApiKey, () => Client(null).GetBalanceAsync());
        var pending = Client(null).FinishOrderAsync(1);
        await Fails(SmsvarErrorCodes.InvalidApiKey, () => pending);
    }),
    ("restricted", async () =>
    {
        var e = await Fails(SmsvarErrorCodes.AccountRestricted, () => Client("RESTRICTED").GetBalanceAsync());
        Same(403, e.HttpStatus);
        Same("account_restricted", e.Response["error"]);
    }),
    ("html response", async () =>
    {
        var e = await Fails(SmsvarErrorCodes.InvalidResponse, () => Client("HTMLKEY", o => o.MaxRetries = 0).GetBalanceAsync());
        Same(503, e.HttpStatus);
        Same(true, e.Message.Contains("firewall"), e.Message + ": ");
    }),
    ("busy answer", async () =>
    {
        var before = (await LastRequest()).GetProperty("count").GetInt32();
        var e = await Fails(SmsvarErrorCodes.TemporarilyUnavailable, () => Client("BUSYKEY", o => o.MaxRetries = 1).GetBalanceAsync());
        Same(503, e.HttpStatus);
        Same(2, (await LastRequest()).GetProperty("count").GetInt32() - before);
        await Fails(SmsvarErrorCodes.TemporarilyUnavailable, () => Client("BUSYKEY", o => o.MaxRetries = 2).BuyNumberAsync(1146));
        Same(3, (await LastRequest()).GetProperty("count").GetInt32() - before);
    }),
    ("price changed", async () =>
    {
        var e = await Fails(SmsvarErrorCodes.PriceChanged, () => Client().BuyNumberAsync(1146, new BuyOptions { MaxPrice = 10 }));
        Same(27.26m, e.NewPrice);
    }),
    ("buy errors", async () =>
    {
        await Fails(SmsvarErrorCodes.NoNumbers, () => Client().BuyNumberAsync(7001));
        var e = await Fails(SmsvarErrorCodes.InsufficientBalance, () => Client().BuyNumberAsync(9000));
        Same(((decimal?)300m, (decimal?)250m), (e.Price, e.Balance));
        await Fails(SmsvarErrorCodes.TierUnavailable, () => Client().BuyNumberAsync(1146, new BuyOptions { Tier = 0.3m }));
        try
        {
            await Client().BuyNumberAsync(1146, new BuyOptions { MaxPrice = 0 });
            throw new Exception("expected ArgumentOutOfRangeException");
        }
        catch (ArgumentOutOfRangeException)
        {
        }
    }),
    ("buy and wait", async () =>
    {
        var c = Client();
        var order = await c.BuyNumberAsync(1146, new BuyOptions { MaxPrice = 40 });
        Same(true, order.OrderId > 0);
        Same(("6281234567890", (decimal?)27.26m, (long?)1796413472L), (order.PhoneNumber, order.Price, order.ExpiresAt?.ToUnixTimeSeconds()));
        Same("40", (await LastRequest()).GetProperty("query").GetProperty("max_price").GetString());
        var sms = await c.WaitForSmsAsync(order.OrderId, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(50));
        Same(OrderStatus.Received, sms.Status);
        Same(("482913", 1, true), (sms.Code, sms.Messages.Count, sms.CanRequestAnother));
        Same(new SmsMessage("482913", "Your WhatsApp code: 482-913", "2026-12-05 21:31:05"), sms.Messages[0]);
        await c.FinishOrderAsync(order.OrderId);
    }),
    ("tier buy", async () =>
    {
        Same(43.62m, (await Client().BuyNumberAsync(1146, new BuyOptions { Tier = 0.25m })).Price);
        Same("0.25", (await LastRequest()).GetProperty("query").GetProperty("tier").GetString());
    }),
    ("cancel", async () =>
    {
        var e = await Fails(SmsvarErrorCodes.CancelTooEarly, () => Client().CancelOrderAsync(601));
        Same(TimeSpan.FromSeconds(42), e.RetryAfter);
        await Fails(SmsvarErrorCodes.AlreadyCompleted, () => Client().CancelOrderAsync(603));
        await Client().CancelOrderAsync(602);
    }),
    ("cancelled and timeout", async () =>
    {
        Same(OrderStatus.Cancelled, (await Client().GetSmsAsync(777)).Status);
        await Fails(SmsvarErrorCodes.OrderCancelled, () => Client().WaitForSmsAsync(777, null, TimeSpan.FromMilliseconds(50)));
        await Fails(SmsvarErrorCodes.Timeout, () => Client().WaitForSmsAsync(888, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(50)));
        await Fails(SmsvarErrorCodes.OrderNotFound, () => Client().GetSmsAsync(404));
    }),
    ("cancellation token", async () =>
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        try
        {
            await Client().WaitForSmsAsync(888, null, TimeSpan.FromMilliseconds(50), cts.Token);
            throw new Exception("expected OperationCanceledException");
        }
        catch (OperationCanceledException)
        {
        }
    }),
    ("minimal sms", async () =>
    {
        var sms = await Client().GetSmsAsync(555);
        Same((555L, OrderStatus.Received, "1234", 0, false, (DateTimeOffset?)null),
            (sms.OrderId, sms.Status, sms.Code, sms.Messages.Count, sms.CanRequestAnother, sms.ExpiresAt));
    }),
    ("finish and repeat", async () =>
    {
        await Fails(SmsvarErrorCodes.FinishNotAllowed, () => Client().FinishOrderAsync(605));
        await Fails(SmsvarErrorCodes.RepeatNotAvailable, () => Client().RequestAnotherSmsAsync(606));
        await Client().RequestAnotherSmsAsync(607);
    }),
    ("orders", async () =>
    {
        var orders = await Client().ListOrdersAsync(2);
        Same(2, orders.Count);
        Same((123457L, OrderStatus.Received, "482913", (decimal?)27.26m), (orders[1].OrderId, orders[1].Status, orders[1].Code, orders[1].Price));
        Same((OrderStatus.Waiting, (string?)null), (orders[0].Status, orders[0].Code));
        var query = (await LastRequest()).GetProperty("query");
        Same("limit=2 offset=0 lang=en", string.Join(" ", query.EnumerateObject().OrderBy(p => p.Name == "lang").Select(p => p.Name + "=" + p.Value.GetString())));
        var rows = await Client().ListOrdersAsync();
        Same((OrderStatus.Cancelled, (decimal?)null, (DateTimeOffset?)null, "Telegram"), (rows[2].Status, rows[2].Price, rows[2].ExpiresAt, rows[2].Platform));
    }),
    ("user agent and lang", async () =>
    {
        await Client("TESTKEY", o => { o.UserAgent = "my-app/2.0"; o.Lang = "tr"; }).GetBalanceAsync();
        var request = await LastRequest();
        Same("my-app/2.0 smsvar-dotnet/" + SmsvarClient.Version, request.GetProperty("user_agent").GetString());
        Same("tr", request.GetProperty("query").GetProperty("lang").GetString());
        try
        {
            Client("x", o => o.Lang = "de");
            throw new Exception("expected ArgumentException");
        }
        catch (ArgumentException)
        {
        }
    }),
    ("network error", async () =>
    {
        var c = new SmsvarClient("SECRETKEY", new SmsvarClientOptions { BaseUrl = "http://127.0.0.1:9/api/", MaxRetries = 0, Timeout = TimeSpan.FromSeconds(2) });
        var e = await Fails(SmsvarErrorCodes.NetworkError, () => c.GetBalanceAsync());
        Same(false, e.ToString().Contains("SECRETKEY"), e + ": ");
    }),
    ("timeout", async () =>
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var c = new SmsvarClient("TESTKEY", new SmsvarClientOptions { BaseUrl = $"http://127.0.0.1:{port}/api/", MaxRetries = 0, Timeout = TimeSpan.FromMilliseconds(300) });
            var e = await Fails(SmsvarErrorCodes.NetworkError, () => c.GetBalanceAsync());
            Same(true, e.Message.Contains("timed out"), e.Message + ": ");
        }
        finally
        {
            listener.Stop();
        }
    }),
    ("own http client", async () =>
    {
        using var own = new HttpClient();
        var c = new SmsvarClient("TESTKEY", new SmsvarClientOptions { BaseUrl = baseUrl, HttpClient = own });
        Same(250m, (await c.GetBalanceAsync()).Balance);
        c.Dispose();
        Same(250m, (await new SmsvarClient("TESTKEY", new SmsvarClientOptions { BaseUrl = baseUrl, HttpClient = own }).GetBalanceAsync()).Balance);
    }),
};

var passed = 0;
var failed = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run();
        passed++;
        Console.WriteLine("ok - " + name);
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"not ok - {name}: {e.GetType().Name}: {e.Message}");
    }
}
Console.WriteLine($"\n{passed} passed, {failed} failed (.NET {Environment.Version})");
if (server != null)
{
    server.Kill();
    server.WaitForExit();
}
return failed > 0 ? 1 : 0;
