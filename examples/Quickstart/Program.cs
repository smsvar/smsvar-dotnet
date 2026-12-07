// Buy a WhatsApp number, wait for the code and close the order.
//
//     SMSVAR_API_KEY=sandbox dotnet run --project examples/Quickstart
//
// With the key "sandbox" nothing is charged: the number is fictional and a code arrives after about 15 seconds.

using Smsvar;

var apiKey = Environment.GetEnvironmentVariable("SMSVAR_API_KEY") ?? SmsvarClient.SandboxKey;
using var client = new SmsvarClient(apiKey, new SmsvarClientOptions { UserAgent = "quickstart/1.0" });

var platforms = await client.ListPlatformsAsync();
var whatsapp = platforms.First(p => p.Name.Equals("whatsapp", StringComparison.OrdinalIgnoreCase));
var offer = (await client.ListCountriesAsync(whatsapp.Id))
    .Where(o => o.Stock > 0)
    .OrderBy(o => o.Recommended ?? 99)
    .ThenBy(o => o.Price)
    .First();
Console.WriteLine($"Buying {offer.Country} for at most {offer.Price:0.00} TRY");

Order order;
try
{
    order = await client.BuyNumberAsync(offer.ServiceId, new BuyOptions { MaxPrice = offer.Price });
}
catch (SmsvarException e) when (e.Code == SmsvarErrorCodes.PriceChanged)
{
    Console.WriteLine($"The price is now {e.NewPrice:0.00} TRY; run again to accept it.");
    return;
}
Console.WriteLine($"Number: +{order.PhoneNumber} (order {order.OrderId})");

try
{
    var sms = await client.WaitForSmsAsync(order.OrderId, TimeSpan.FromMinutes(5));
    Console.WriteLine("Code: " + sms.Code);
    await client.FinishOrderAsync(order.OrderId);
}
catch (SmsvarException e) when (e.Code == SmsvarErrorCodes.Timeout)
{
    await client.CancelOrderAsync(order.OrderId);   // allowed 2-10 minutes after purchase; the price goes back to the balance
    Console.WriteLine("No SMS in 5 minutes, the order was cancelled.");
}
