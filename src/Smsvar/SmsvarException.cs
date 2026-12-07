using System;
using System.Collections.Generic;

namespace Smsvar
{
    /// <summary>
    /// Thrown for every failed request. Branch on <see cref="Code"/> (see <see cref="SmsvarErrorCodes"/>);
    /// the message follows the client language.
    /// </summary>
    public sealed class SmsvarException : Exception
    {
        private static readonly IReadOnlyDictionary<string, object?> Empty = new Dictionary<string, object?>();

        /// <summary>Creates an error.</summary>
        /// <param name="code">Stable error code.</param>
        /// <param name="message">Human-readable message.</param>
        /// <param name="httpStatus">HTTP status of the response, if one was received.</param>
        /// <param name="response">Raw JSON body of the error response.</param>
        /// <param name="innerException">Underlying cause of network errors.</param>
        public SmsvarException(string code, string message, int? httpStatus = null,
            IReadOnlyDictionary<string, object?>? response = null, Exception? innerException = null)
            : base(message, innerException)
        {
            Code = code;
            HttpStatus = httpStatus;
            Response = response ?? Empty;
        }

        /// <summary>Stable error code, for example "price_changed".</summary>
        public string Code { get; }

        /// <summary>HTTP status of the response; null when no response was received.</summary>
        public int? HttpStatus { get; }

        /// <summary>Raw JSON body of the error response (numbers are decimal).</summary>
        public IReadOnlyDictionary<string, object?> Response { get; }

        /// <summary>Current price for "price_changed"; buy again with it as MaxPrice to accept it.</summary>
        public decimal? NewPrice => Number("new_price") ?? Number("yeni_fiyat");

        /// <summary>Time until the order can be cancelled, for "cancel_too_early".</summary>
        public TimeSpan? RetryAfter => Number("retry_after") is decimal seconds ? TimeSpan.FromSeconds((double)seconds) : (TimeSpan?)null;

        /// <summary>Price of the number, for "insufficient_balance".</summary>
        public decimal? Price => Number("price");

        /// <summary>Balance at the time of the request, for "insufficient_balance".</summary>
        public decimal? Balance => Number("balance");

        private decimal? Number(string key) => Response.TryGetValue(key, out var value) ? Values.Decimal(value) : null;
    }

    /// <summary>Error codes of <see cref="SmsvarException.Code"/>.</summary>
    public static class SmsvarErrorCodes
    {
#pragma warning disable CS1591
        public const string InvalidApiKey = "invalid_api_key";
        public const string AccountRestricted = "account_restricted";
        public const string ServiceNotFound = "service_not_found";
        public const string ServiceUnavailable = "service_unavailable";
        public const string NoNumbers = "no_numbers";
        public const string TierUnavailable = "tier_unavailable";
        public const string PriceChanged = "price_changed";
        public const string InsufficientBalance = "insufficient_balance";
        public const string TemporarilyUnavailable = "temporarily_unavailable";
        public const string InternalError = "internal_error";
        public const string OrderNotFound = "order_not_found";
        public const string OrderExpired = "order_expired";
        public const string AlreadyCompleted = "already_completed";
        public const string AlreadyCancelled = "already_cancelled";
        public const string CancelTooEarly = "cancel_too_early";
        public const string CancelWindowClosed = "cancel_window_closed";
        public const string CancelNotAllowed = "cancel_not_allowed";
        public const string CancelFailed = "cancel_failed";
        public const string RepeatNotAvailable = "repeat_not_available";
        public const string RepeatFailed = "repeat_failed";
        public const string FinishNotAllowed = "finish_not_allowed";
        public const string NotSupported = "not_supported";
        public const string InvalidParameter = "invalid_parameter";
#pragma warning restore CS1591

        /// <summary>WaitForSmsAsync: no SMS within the timeout.</summary>
        public const string Timeout = "timeout";

        /// <summary>WaitForSmsAsync: the order was cancelled or expired.</summary>
        public const string OrderCancelled = "order_cancelled";

        /// <summary>The API could not be reached.</summary>
        public const string NetworkError = "network_error";

        /// <summary>The API did not answer with JSON.</summary>
        public const string InvalidResponse = "invalid_response";

        /// <summary>HTTP 4xx/5xx without an error code.</summary>
        public const string HttpError = "http_error";

        /// <summary>A failed response without an error code.</summary>
        public const string RequestFailed = "request_failed";
    }
}
