using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Smsvar
{
    /// <summary>
    /// Client for the SMSVAR SMS verification API. Create one and reuse it; it is safe for concurrent use.
    /// </summary>
    /// <example>
    /// <code>
    /// using var client = new SmsvarClient("YOUR_API_KEY");
    /// var order = await client.BuyNumberAsync(1146, new BuyOptions { MaxPrice = 40 });
    /// var sms = await client.WaitForSmsAsync(order.OrderId);
    /// Console.WriteLine(sms.Code);
    /// </code>
    /// Use <see cref="Sandbox"/> to try every method for free: numbers are fictional, a code arrives
    /// after about 15 seconds and nothing is charged.
    /// </example>
    public sealed class SmsvarClient : IDisposable
    {
        /// <summary>Version of this SDK.</summary>
        public const string Version = "1.0.0";

        /// <summary>Address of the API.</summary>
        public const string DefaultBaseUrl = "https://smsvar.com/api/";

        /// <summary>API key of test mode.</summary>
        public const string SandboxKey = "sandbox";

        private static readonly string[] Languages = { "tr", "en", "zh", "pt", "es" };
        private static readonly Regex HtmlTags = new Regex("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.Compiled);

        private readonly string? _apiKey;
        private readonly string _baseUrl;
        private readonly string _lang;
        private readonly TimeSpan _timeout;
        private readonly int _maxRetries;
        private readonly string _userAgent;
        private readonly HttpClient _http;
        private readonly bool _ownsHttp;

        /// <summary>Creates a client.</summary>
        /// <param name="apiKey">
        /// API key from the Profile page of the panel, or <see cref="SandboxKey"/> for test mode.
        /// Catalog methods (ListPlatforms, ListCountries, GetPrice) work without a key.
        /// </param>
        /// <param name="options">Optional settings.</param>
        public SmsvarClient(string? apiKey = null, SmsvarClientOptions? options = null)
        {
            options ??= new SmsvarClientOptions();
            if (Array.IndexOf(Languages, options.Lang) < 0)
            {
                throw new ArgumentException("Lang must be one of: " + string.Join(", ", Languages), nameof(options));
            }
            if (options.Timeout <= TimeSpan.Zero)
            {
                throw new ArgumentException("Timeout must be greater than zero", nameof(options));
            }
            if (string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                throw new ArgumentException("BaseUrl is required", nameof(options));
            }
            _apiKey = apiKey;
            _baseUrl = options.BaseUrl.EndsWith("/", StringComparison.Ordinal) ? options.BaseUrl : options.BaseUrl + "/";
            _lang = options.Lang;
            _timeout = options.Timeout;
            _maxRetries = Math.Max(0, options.MaxRetries);
            var sdk = "smsvar-dotnet/" + Version;
            _userAgent = string.IsNullOrWhiteSpace(options.UserAgent) ? sdk : options.UserAgent!.Trim() + " " + sdk;
            if (options.HttpClient != null)
            {
                _http = options.HttpClient;
            }
            else
            {
                var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
                _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
                _ownsHttp = true;
            }
        }

        /// <summary>A client in test mode (API key "sandbox").</summary>
        /// <param name="options">Optional settings.</param>
        public static SmsvarClient Sandbox(SmsvarClientOptions? options = null) => new SmsvarClient(SandboxKey, options);

        // ------------------------------------------------------------ catalog (no key needed)

        /// <summary>Platforms on sale, most used first.</summary>
        public async Task<IReadOnlyList<Platform>> ListPlatformsAsync(CancellationToken cancellationToken = default)
        {
            var data = await RequestAsync("getCategories", null, true, cancellationToken).ConfigureAwait(false);
            return Rows(data).Select(r => new Platform(Values.Int(Get(r, "id")) ?? 0, Values.String(Get(r, "name")) ?? "")).ToList();
        }

        /// <summary>Countries of a platform with live price and stock. Recommended countries have Recommended set (1 is best).</summary>
        /// <param name="platformId">Id from <see cref="ListPlatformsAsync"/>.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<IReadOnlyList<CountryOffer>> ListCountriesAsync(int platformId, CancellationToken cancellationToken = default)
        {
            var data = await RequestAsync("getServicesLive/" + platformId.ToString(CultureInfo.InvariantCulture), null, true, cancellationToken).ConfigureAwait(false);
            return Rows(data).Select(r => new CountryOffer(
                Values.Int(Get(r, "id")) ?? 0,
                Values.String(Get(r, "name")) ?? "",
                Values.Decimal(Get(r, "price")) ?? 0m,
                Values.Int(Get(r, "stock")) ?? 0,
                Values.Int(Get(r, "recommended")),
                Values.String(Get(r, "iso2")))).ToList();
        }

        /// <summary>Live price and stock of one country offer.</summary>
        /// <param name="serviceId">Service id from <see cref="ListCountriesAsync"/>.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<ServicePrice> GetPriceAsync(int serviceId, CancellationToken cancellationToken = default)
        {
            var r = Object(await RequestAsync("getServiceDetails/" + serviceId.ToString(CultureInfo.InvariantCulture), null, true, cancellationToken).ConfigureAwait(false));
            return new ServicePrice(Values.Int(Get(r, "id")) ?? serviceId, Values.Decimal(Get(r, "price")) ?? 0m, Values.Int(Get(r, "stock")) ?? 0);
        }

        // ------------------------------------------------------------ account

        /// <summary>Balance of the account.</summary>
        public async Task<AccountBalance> GetBalanceAsync(CancellationToken cancellationToken = default)
        {
            var r = Object(await KeyedAsync("getBalance", null, true, cancellationToken).ConfigureAwait(false));
            return new AccountBalance(Values.Decimal(Get(r, "balance")) ?? 0m, Values.Decimal(Get(r, "total_spent")) ?? 0m);
        }

        /// <summary>Optional price tiers. Pass a tier's Tier to <see cref="BuyOptions.Tier"/> to pay that price.</summary>
        /// <param name="serviceId">Service id.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<PriceOptions> GetPriceOptionsAsync(int serviceId, CancellationToken cancellationToken = default)
        {
            var r = Object(await KeyedAsync("getServiceOffers/" + serviceId.ToString(CultureInfo.InvariantCulture), null, true, cancellationToken).ConfigureAwait(false));
            var tiers = Rows(Get(r, "tiers"))
                .Select(t => new PriceTier(Values.Decimal(Get(t, "tier_key")) ?? 0m, Values.Decimal(Get(t, "price")) ?? 0m, Values.Int(Get(t, "stock")) ?? 0))
                .ToList();
            return new PriceOptions(Values.Decimal(Get(r, "auto_price")), tiers);
        }

        // ------------------------------------------------------------ orders

        /// <summary>
        /// Buys a number; the price is taken from your balance. Never retried automatically: after a
        /// network error, check <see cref="ListOrdersAsync"/> before buying again.
        /// </summary>
        /// <param name="serviceId">Service id from <see cref="ListCountriesAsync"/>.</param>
        /// <param name="options">Max price, price tier and test scenario.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<Order> BuyNumberAsync(int serviceId, BuyOptions? options = null, CancellationToken cancellationToken = default)
        {
            var query = new Dictionary<string, string>();
            if (options?.MaxPrice != null)
            {
                if (options.MaxPrice.Value <= 0m)
                {
                    throw new ArgumentOutOfRangeException(nameof(options), "MaxPrice must be greater than 0");
                }
                query["max_price"] = Decimal(options.MaxPrice.Value);
            }
            if (options?.Tier != null)
            {
                query["tier"] = Decimal(options.Tier.Value);
            }
            if (!string.IsNullOrEmpty(options?.Scenario))
            {
                query["scenario"] = options!.Scenario!;
            }
            var path = "getNumber/" + serviceId.ToString(CultureInfo.InvariantCulture);
            var r = Object(await KeyedAsync(path, query, false, cancellationToken).ConfigureAwait(false));
            return new Order(Values.Long(Get(r, "number_id")) ?? 0, Values.String(Get(r, "number")) ?? "",
                Values.Decimal(Get(r, "price")), Values.Time(Get(r, "expires_at")));
        }

        /// <summary>State of an order and the code if it arrived. Poll every 5 to 10 seconds.</summary>
        /// <param name="orderId">Order id.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<Sms> GetSmsAsync(long orderId, CancellationToken cancellationToken = default)
        {
            var r = Object(await KeyedAsync("getMessage/" + orderId.ToString(CultureInfo.InvariantCulture), null, true, cancellationToken).ConfigureAwait(false));
            var messages = Rows(Get(r, "messages"))
                .Select(m => new SmsMessage(Values.String(Get(m, "code")), Values.String(Get(m, "text")), Values.String(Get(m, "date"))))
                .ToList();
            return new Sms(Values.Long(Get(r, "id")) ?? orderId, Values.Status(Get(r, "status")), Values.String(Get(r, "code")), messages,
                Values.Long(Get(r, "can_repeat")) == 1, Values.Time(Get(r, "expires_at")));
        }

        /// <summary>
        /// Polls <see cref="GetSmsAsync"/> until the code arrives. Throws <see cref="SmsvarException"/>
        /// "order_cancelled" if the order is cancelled or expires (its price is refunded to the balance)
        /// and "timeout" after <paramref name="timeout"/>.
        /// </summary>
        /// <param name="orderId">Order id.</param>
        /// <param name="timeout">How long to wait; default 20 minutes.</param>
        /// <param name="interval">Time between checks; default 5 seconds.</param>
        /// <param name="cancellationToken">Stops waiting.</param>
        public async Task<Sms> WaitForSmsAsync(long orderId, TimeSpan? timeout = null, TimeSpan? interval = null, CancellationToken cancellationToken = default)
        {
            var limit = timeout ?? TimeSpan.FromMinutes(20);
            var step = interval ?? TimeSpan.FromSeconds(5);
            var clock = Stopwatch.StartNew();
            while (true)
            {
                var sms = await GetSmsAsync(orderId, cancellationToken).ConfigureAwait(false);
                if (sms.Status == OrderStatus.Received)
                {
                    return sms;
                }
                if (sms.Status == OrderStatus.Cancelled)
                {
                    throw new SmsvarException(SmsvarErrorCodes.OrderCancelled, "The order was cancelled or expired; its price was refunded to the balance.");
                }
                var left = limit - clock.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    throw new SmsvarException(SmsvarErrorCodes.Timeout, "No SMS arrived within " + limit.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " seconds.");
                }
                await Task.Delay(left < step ? left : step, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>Asks for one more SMS to the same number at no extra cost (when CanRequestAnother is true).</summary>
        /// <param name="orderId">Order id.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public Task RequestAnotherSmsAsync(long orderId, CancellationToken cancellationToken = default) =>
            KeyedAsync("requestAnotherSms/" + orderId.ToString(CultureInfo.InvariantCulture), null, false, cancellationToken);

        /// <summary>Closes an order after using its code.</summary>
        /// <param name="orderId">Order id.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public Task FinishOrderAsync(long orderId, CancellationToken cancellationToken = default) =>
            KeyedAsync("finishActivation/" + orderId.ToString(CultureInfo.InvariantCulture), null, false, cancellationToken);

        /// <summary>
        /// Cancels an order that has no code and refunds its price to the balance. Allowed from 2 to 10 minutes
        /// after purchase; before that "cancel_too_early" with <see cref="SmsvarException.RetryAfter"/>. An order
        /// without a code is cancelled automatically when it expires.
        /// </summary>
        /// <param name="orderId">Order id.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public Task CancelOrderAsync(long orderId, CancellationToken cancellationToken = default) =>
            KeyedAsync("cancelNumber/" + orderId.ToString(CultureInfo.InvariantCulture), null, false, cancellationToken);

        /// <summary>Your orders, newest first.</summary>
        /// <param name="limit">At most 500; null returns all orders.</param>
        /// <param name="offset">Rows to skip.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public async Task<IReadOnlyList<OrderInfo>> ListOrdersAsync(int? limit = null, int offset = 0, CancellationToken cancellationToken = default)
        {
            Dictionary<string, string>? query = null;
            if (limit.HasValue)
            {
                query = new Dictionary<string, string>
                {
                    ["limit"] = Math.Max(1, Math.Min(500, limit.Value)).ToString(CultureInfo.InvariantCulture),
                    ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
                };
            }
            var r = Object(await KeyedAsync("getActivations", query, true, cancellationToken).ConfigureAwait(false));
            return Rows(Get(r, "data")).Select(x => new OrderInfo(
                Values.Long(Get(x, "id")) ?? 0,
                Values.String(Get(x, "number")) ?? "",
                Values.Int(Get(x, "service_id")) ?? 0,
                Values.String(Get(x, "category_name")) ?? "",
                Values.String(Get(x, "service_name")) ?? "",
                Values.Status(Get(x, "status")),
                Values.String(Get(x, "message")),
                Values.Decimal(Get(x, "buy_price")),
                Values.Time(Get(x, "time")),
                Values.Time(Get(x, "expires_at")),
                Values.Long(Get(x, "can_repeat")) == 1)).ToList();
        }

        /// <summary>Disposes the HttpClient created by this client (not one passed in the options).</summary>
        public void Dispose()
        {
            if (_ownsHttp)
            {
                _http.Dispose();
            }
        }

        // ------------------------------------------------------------ HTTP

        private async Task<object?> KeyedAsync(string path, Dictionary<string, string>? query, bool retry, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(_apiKey))
            {
                throw new SmsvarException(SmsvarErrorCodes.InvalidApiKey, "This method needs an API key. Get it on the Profile page of the panel.");
            }
            return await RequestAsync(Uri.EscapeDataString(_apiKey) + "/" + path, query, retry, cancellationToken).ConfigureAwait(false);
        }

        private async Task<object?> RequestAsync(string path, Dictionary<string, string>? query, bool retry, CancellationToken cancellationToken)
        {
            var parameters = new Dictionary<string, string>(query ?? new Dictionary<string, string>()) { ["lang"] = _lang };
            var url = _baseUrl + path + "?" + string.Join("&", parameters.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
            var attempts = 1 + (retry ? _maxRetries : 0);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await SendAsync(url, cancellationToken).ConfigureAwait(false);
                }
                catch (SmsvarException e) when (attempt < attempts - 1 && IsTemporary(e))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * (1 << attempt)), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private static bool IsTemporary(SmsvarException e) =>
            e.Code == SmsvarErrorCodes.NetworkError || e.HttpStatus == 429 || e.HttpStatus >= 500;

        private async Task<object?> SendAsync(string url, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            int status;
            string body;
            try
            {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                status = (int)response.StatusCode;
                var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                body = Encoding.UTF8.GetString(bytes);
            }
            catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
            {
                throw new SmsvarException(SmsvarErrorCodes.NetworkError, "Could not reach the SMSVAR API: timed out", innerException: e);
            }
            catch (HttpRequestException e)
            {
                var reason = e.InnerException?.Message ?? e.Message;
                if (!string.IsNullOrEmpty(_apiKey))
                {
                    reason = reason.Replace(_apiKey, "***");
                }
                throw new SmsvarException(SmsvarErrorCodes.NetworkError, "Could not reach the SMSVAR API: " + reason);
            }
            return Decode(status, body);
        }

        private static object? Decode(int status, string body)
        {
            var text = body.Trim();
            object? data = null;
            if (text.Length > 0)
            {
                try
                {
                    data = Json.Parse(text);
                }
                catch (FormatException)
                {
                    data = null;
                }
            }
            if (data == null)
            {
                var snippet = Whitespace.Replace(HtmlTags.Replace(text, " "), " ").Trim();
                if (snippet.Length > 160)
                {
                    snippet = snippet.Substring(0, 160);
                }
                var hint = text.Contains("One moment") ? " The request may have been blocked by a firewall; send a descriptive User-Agent." : "";
                throw new SmsvarException(SmsvarErrorCodes.InvalidResponse,
                    "Unexpected response (HTTP " + status + "): " + (snippet.Length > 0 ? snippet : "empty body") + hint, status);
            }
            if (data is Dictionary<string, object?> obj)
            {
                var code = obj.TryGetValue("error_code", out var c) ? c as string ?? "" : "";
                var failed = (obj.TryGetValue("success", out var s) && s is bool ok && !ok)
                             || (obj.TryGetValue("error", out var err) && err is string errText && errText.Trim().Length > 0);
                if (code.Length > 0 || failed || status >= 400)
                {
                    var message = new[] { "message", "error", "title" }
                        .Select(k => obj.TryGetValue(k, out var v) ? v as string : null)
                        .FirstOrDefault(v => v != null && v.Trim().Length > 0) ?? "Request failed (HTTP " + status + ").";
                    if (code.Length == 0)
                    {
                        code = status >= 400 ? SmsvarErrorCodes.HttpError : SmsvarErrorCodes.RequestFailed;
                    }
                    throw new SmsvarException(code, message, status, obj);
                }
            }
            else if (status >= 400)
            {
                throw new SmsvarException(SmsvarErrorCodes.HttpError, "Request failed (HTTP " + status + ").", status);
            }
            return data;
        }

        private static object? Get(Dictionary<string, object?> row, string key) => row.TryGetValue(key, out var value) ? value : null;

        private static Dictionary<string, object?> Object(object? value) =>
            value as Dictionary<string, object?> ?? new Dictionary<string, object?>();

        private static IEnumerable<Dictionary<string, object?>> Rows(object? value) =>
            value is List<object?> list ? list.OfType<Dictionary<string, object?>>() : Enumerable.Empty<Dictionary<string, object?>>();

        private static string Decimal(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
    }
}
