using System;
using System.Collections.Generic;

namespace Smsvar
{
    /// <summary>State of an order.</summary>
    public enum OrderStatus
    {
        /// <summary>No code yet.</summary>
        Waiting,
        /// <summary>The code arrived.</summary>
        Received,
        /// <summary>Cancelled or expired; the price was refunded to the balance.</summary>
        Cancelled,
    }

    /// <summary>An app or website you can receive codes for (WhatsApp, Telegram, ...).</summary>
    /// <param name="Id">Platform id for <see cref="SmsvarClient.ListCountriesAsync"/>.</param>
    /// <param name="Name">Platform name.</param>
    public sealed record Platform(int Id, string Name);

    /// <summary>One country of a platform. Buy it with <paramref name="ServiceId"/>.</summary>
    /// <param name="ServiceId">Service id for <see cref="SmsvarClient.BuyNumberAsync"/>.</param>
    /// <param name="Country">Country name.</param>
    /// <param name="Price">Live price in Turkish lira (TRY).</param>
    /// <param name="Stock">Numbers in stock.</param>
    /// <param name="Recommended">Rank of a recommended country (1 is best), or null.</param>
    /// <param name="Iso2">ISO 3166-1 alpha-2 code of recommended countries.</param>
    public sealed record CountryOffer(int ServiceId, string Country, decimal Price, int Stock, int? Recommended, string? Iso2);

    /// <summary>Live price and stock of one country offer.</summary>
    /// <param name="ServiceId">Service id.</param>
    /// <param name="Price">Live price in Turkish lira (TRY).</param>
    /// <param name="Stock">Numbers in stock.</param>
    public sealed record ServicePrice(int ServiceId, decimal Price, int Stock);

    /// <summary>An optional price level. Pass <paramref name="Tier"/> to <see cref="BuyOptions.Tier"/> to pay that price.</summary>
    /// <param name="Tier">Tier key.</param>
    /// <param name="Price">Price of the tier (TRY).</param>
    /// <param name="Stock">Numbers in stock at this price.</param>
    public sealed record PriceTier(decimal Tier, decimal Price, int Stock);

    /// <summary>Price tiers of an offer.</summary>
    /// <param name="AutoPrice">Price without a tier, or null.</param>
    /// <param name="Tiers">Optional price tiers.</param>
    public sealed record PriceOptions(decimal? AutoPrice, IReadOnlyList<PriceTier> Tiers);

    /// <summary>Balance of the account in Turkish lira (TRY).</summary>
    /// <param name="Balance">Current balance.</param>
    /// <param name="TotalSpent">Total spent.</param>
    public sealed record AccountBalance(decimal Balance, decimal TotalSpent);

    /// <summary>A number you bought.</summary>
    /// <param name="OrderId">Order id for the other order methods.</param>
    /// <param name="PhoneNumber">Phone number with the country code and no "+".</param>
    /// <param name="Price">Price paid (TRY).</param>
    /// <param name="ExpiresAt">When the order expires (20 minutes after purchase).</param>
    public sealed record Order(long OrderId, string PhoneNumber, decimal? Price, DateTimeOffset? ExpiresAt);

    /// <summary>One SMS received for an order.</summary>
    /// <param name="Code">Code in the SMS.</param>
    /// <param name="Text">Full text of the SMS.</param>
    /// <param name="Date">Time the SMS arrived.</param>
    public sealed record SmsMessage(string? Code, string? Text, string? Date);

    /// <summary>State of an order and the code if it arrived.</summary>
    /// <param name="OrderId">Order id.</param>
    /// <param name="Status">Waiting, Received or Cancelled.</param>
    /// <param name="Code">The code, when <paramref name="Status"/> is Received.</param>
    /// <param name="Messages">Every SMS received for the order.</param>
    /// <param name="CanRequestAnother">One more SMS can be requested with <see cref="SmsvarClient.RequestAnotherSmsAsync"/>.</param>
    /// <param name="ExpiresAt">When the order expires.</param>
    public sealed record Sms(long OrderId, OrderStatus Status, string? Code, IReadOnlyList<SmsMessage> Messages, bool CanRequestAnother, DateTimeOffset? ExpiresAt);

    /// <summary>One row of <see cref="SmsvarClient.ListOrdersAsync"/>.</summary>
    /// <param name="OrderId">Order id.</param>
    /// <param name="PhoneNumber">Phone number with the country code and no "+".</param>
    /// <param name="ServiceId">Service id.</param>
    /// <param name="Platform">Platform name.</param>
    /// <param name="Country">Country name.</param>
    /// <param name="Status">Waiting, Received or Cancelled.</param>
    /// <param name="Code">The code, if it arrived.</param>
    /// <param name="Price">Price paid (TRY), or null when unknown.</param>
    /// <param name="CreatedAt">Purchase time.</param>
    /// <param name="ExpiresAt">Expiry time, or null when unknown.</param>
    /// <param name="CanRequestAnother">One more SMS can be requested.</param>
    public sealed record OrderInfo(long OrderId, string PhoneNumber, int ServiceId, string Platform, string Country, OrderStatus Status,
        string? Code, decimal? Price, DateTimeOffset? CreatedAt, DateTimeOffset? ExpiresAt, bool CanRequestAnother);

    /// <summary>Optional parameters of <see cref="SmsvarClient.BuyNumberAsync"/>.</summary>
    public sealed class BuyOptions
    {
        /// <summary>
        /// Highest price you accept (TRY). If the live price is higher, nothing is charged and
        /// <see cref="SmsvarException"/> "price_changed" is thrown with <see cref="SmsvarException.NewPrice"/>.
        /// </summary>
        public decimal? MaxPrice { get; set; }

        /// <summary>A tier from <see cref="SmsvarClient.GetPriceOptionsAsync"/> to pay that price.</summary>
        public decimal? Tier { get; set; }

        /// <summary>Test mode only: no_sms, no_numbers, no_balance or price_changed.</summary>
        public string? Scenario { get; set; }
    }

    /// <summary>Options of <see cref="SmsvarClient"/>.</summary>
    public sealed class SmsvarClientOptions
    {
        /// <summary>Address of the API.</summary>
        public string BaseUrl { get; set; } = SmsvarClient.DefaultBaseUrl;

        /// <summary>Language of error messages: tr, en, zh, pt or es.</summary>
        public string Lang { get; set; } = "en";

        /// <summary>Time limit of each request.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>Retries of read-only calls on network errors, HTTP 429 and 5xx.</summary>
        public int MaxRetries { get; set; } = 2;

        /// <summary>Your app name, sent before smsvar-dotnet/x.y.z in the User-Agent header.</summary>
        public string? UserAgent { get; set; }

        /// <summary>Your own HttpClient (for example from IHttpClientFactory). It is not disposed by the client.</summary>
        public System.Net.Http.HttpClient? HttpClient { get; set; }
    }
}
