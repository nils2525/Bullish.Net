using System.Runtime.CompilerServices;
using Bullish.Net.Clients;
using Bullish.Net.Clients.ExchangeApi;
using Bullish.Net.Objects.Models;
using CryptoExchange.Net;
using CryptoExchange.Net.Authentication;
using CryptoExchange.Net.Clients;
using CryptoExchange.Net.Objects;
using System.Text.Json;

namespace Bullish.Net
{
    internal class BullishAuthenticationProvider : AuthenticationProvider<HMACCredential>
    {
        // Bullish JWTs last 24 hours. REST requests and socket handshakes recheck this shorter local lifetime.
        private static readonly TimeSpan JwtTtl = TimeSpan.FromHours(12);

        private static object _nonceLock = new();
        private static long _lastLoginNonce = 0;
        private static long _lastSignedRequestNonce = 0;

        private readonly object _authLock = new();
        // A closed connection must not keep its handshake headers or JWT alive through this provider.
        private readonly ConditionalWeakTable<IDictionary<string, string>, BullishAuthenticationProvider> _trackedSocketHeaders = new();
        private readonly SemaphoreSlim _authSemaphore = new(1, 1);
        private readonly ApiProxy? _proxy;

        private BullishAuthResponse? _authData = null;
        private DateTime _jwtValidUntil = DateTime.MinValue;

        public override string Key => ApiCredentials.Key;

        /// <summary>Captures the parent's proxy for login, logout and later token refresh helpers.</summary>
        public BullishAuthenticationProvider(HMACCredential credentials, ApiProxy? proxy = null) : base(credentials)
        {
            _proxy = CopyProxy(proxy);
        }

        private static ApiProxy? CopyProxy(ApiProxy? proxy)
            => proxy == null ? null : new ApiProxy(proxy.Host, proxy.Port, proxy.Login, proxy.Password);

        private string GenerateLoginNonce()
        {
            lock (_nonceLock)
            {
                var nonce = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (nonce <= _lastLoginNonce)
                    nonce = _lastLoginNonce + 1;
                _lastLoginNonce = nonce;
                return nonce.ToString();
            }
        }

        private string GenerateSignedRequestNonce()
        {
            lock (_nonceLock)
            {
                var nonce = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;
                if (nonce <= _lastSignedRequestNonce)
                    nonce = _lastSignedRequestNonce + 1;
                _lastSignedRequestNonce = nonce;
                return nonce.ToString();
            }
        }

        public override void ProcessRequest(RestApiClient apiClient, RestRequestConfiguration requestConfig)
        {
            var definition = requestConfig.RequestDefinition;
            if (!definition.Authenticated)
                return;

            requestConfig.Headers ??= new Dictionary<string, string>();

            var timestamp = GetMillisecondTimestamp(apiClient);
            if (definition.Path.Contains("/hmac/login"))
            {
                var nonce = GenerateLoginNonce();
                requestConfig.Headers["BX-TIMESTAMP"] = timestamp;
                requestConfig.Headers["BX-NONCE"] = nonce;
                requestConfig.Headers["BX-PUBLIC-KEY"] = ApiCredentials.Key;
                var requestPath = new Uri(definition.BaseAddress).AbsolutePath.TrimEnd('/') + definition.Path;
                var signaturePayload = $"{timestamp}{nonce}{definition.Method.Method.ToUpperInvariant()}{requestPath}";
                requestConfig.Headers["BX-SIGNATURE"] = SignHMACSHA256(ApiCredentials, signaturePayload, SignOutputType.Hex).ToLowerInvariant();
                return;
            }

            SetAuthHeaders(requestConfig.Headers);
            if (IsSignedRequest(requestConfig))
                SetSignedRequestHeaders(requestConfig, timestamp);
        }

        private void SetSignedRequestHeaders(RestRequestConfiguration requestConfig, string timestamp)
        {
            var nonce = GenerateSignedRequestNonce();
            var bodyContent = string.Empty;
            if (requestConfig.BodyParameters?.Count > 0)
            {
                bodyContent = JsonSerializer.Serialize(requestConfig.BodyParameters);
                requestConfig.SetBodyContent(bodyContent);
            }

            var definition = requestConfig.RequestDefinition;
            var requestPath = new Uri(definition.BaseAddress).AbsolutePath.TrimEnd('/') + definition.Path;
            var signaturePayload = $"{timestamp}{nonce}{definition.Method.Method.ToUpperInvariant()}{requestPath}{bodyContent}";
            var hashedPayload = SignSHA256(signaturePayload, SignOutputType.Hex).ToLowerInvariant();
            requestConfig.Headers!["BX-TIMESTAMP"] = timestamp;
            requestConfig.Headers["BX-NONCE"] = nonce;
            requestConfig.Headers["BX-SIGNATURE"] = SignHMACSHA256(ApiCredentials, hashedPayload, SignOutputType.Hex).ToLowerInvariant();
        }

        private static bool IsSignedRequest(RestRequestConfiguration requestConfig)
            => requestConfig.RequestDefinition.Method == HttpMethod.Post
               && (requestConfig.RequestDefinition.Path == "/v2/orders" || requestConfig.RequestDefinition.Path == "/v2/command");

        private static HttpResult CreateSuccessfulResult()
            => new() { Exchange = BullishExchange.ExchangeName };

        private void ClearAuthorizationLocked()
        {
            Volatile.Write(ref _authData, null);
            _jwtValidUntil = DateTime.MinValue;

            foreach (var (headers, _) in _trackedSocketHeaders)
                headers.Remove("Cookie");
        }

        private string? GetAuthToken()
            => Volatile.Read(ref _authData)?.Token;

        private void SetSocketAuthCookie(IDictionary<string, string> headers)
        {
            while (true)
            {
                var token = GetAuthToken();
                if (token == null)
                    headers.Remove("Cookie");
                else
                    headers["Cookie"] = "JWT_COOKIE=" + token;

                if (token == GetAuthToken())
                    return;
            }
        }

        private async Task<HttpResult> LogoutTokenAsync(BullishEnvironment environment, string token, CancellationToken ct = default)
        {
            using var client = new BullishRestClient(o => { o.Environment = environment; o.Proxy = CopyProxy(_proxy); });
            return await ((BullishRestClientExchangeApi)client.ExchangeApi).LogoutTokenAsync(token, ct).ConfigureAwait(false);
        }

        public void SetAuthHeaders(IDictionary<string, string> headers)
        {
            var token = GetAuthToken();
            if (token == null)
                headers.Remove("Authorization");
            else
                headers["Authorization"] = "Bearer " + token;
        }

        public void SetSocketAuthHeaders(IDictionary<string, string> headers)
        {
            _trackedSocketHeaders.TryAdd(headers, this);
            SetSocketAuthCookie(headers);
        }

        public void ClearAuthorization()
        {
            lock (_authLock)
            {
                ClearAuthorizationLocked();
            }
        }

        /// <summary>
        /// Logs out the currently cached JWT and clears local authorization state on success.
        /// </summary>
        internal async Task<HttpResult> LogoutAsync(BullishEnvironment environment, CancellationToken ct = default)
        {
            await _authSemaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var token = GetAuthToken();
                if (string.IsNullOrWhiteSpace(token))
                {
                    ClearAuthorization();
                    return CreateSuccessfulResult();
                }

                var result = await LogoutTokenAsync(environment, token, ct).ConfigureAwait(false);
                if (result.Success)
                    ClearAuthorization();

                return result;
            }
            finally
            {
                _authSemaphore.Release();
            }
        }

        /// <summary>Obtains or reuses the JWT for the provided environment.</summary>
        public async Task EnsureAuthorizedAsync(BullishEnvironment environment, bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            await _authSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string? previousToken;
                lock (_authLock)
                {
                    var currentAuthData = Volatile.Read(ref _authData);
                    if (!forceRefresh && currentAuthData?.Token != null && DateTime.UtcNow <= _jwtValidUntil)
                        return;

                    previousToken = currentAuthData?.Token;
                    ClearAuthorizationLocked();
                }

                if (!string.IsNullOrWhiteSpace(previousToken))
                {
                    try
                    {
                        await LogoutTokenAsync(environment, previousToken, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        // A stale token should not prevent obtaining the replacement token.
                    }
                }

                using var client = new BullishRestClient(o => { o.Environment = environment; o.ApiCredentials = ApiCredentials; o.Proxy = CopyProxy(_proxy); });
                cancellationToken.ThrowIfCancellationRequested();
                var result = await client.ExchangeApi.Account.LoginHmac(cancellationToken).ConfigureAwait(false);
                // Bullish rejects a login if its signed timestamp is more than five seconds old.
                // A fresh signature can recover a delayed request without retrying permission failures.
                var loginErrorMessage = result.Error?.Message ?? result.Error?.ErrorDescription;
                if (!result.Success && loginErrorMessage?.Contains("Provided timestamp is invalid", StringComparison.OrdinalIgnoreCase) == true)
                    result = await client.ExchangeApi.Account.LoginHmac(cancellationToken).ConfigureAwait(false);

                if (!result.Success)
                    throw new Exception($"Failed to authenticate: {result.Error}");

                lock (_authLock)
                {
                    Volatile.Write(ref _authData, result.Data);
                    _jwtValidUntil = DateTime.UtcNow.Add(JwtTtl);

                    var cookieValue = "JWT_COOKIE=" + result.Data.Token;
                    foreach (var (headers, _) in _trackedSocketHeaders)
                        headers["Cookie"] = cookieValue;
                }
            }
            finally
            {
                _authSemaphore.Release();
            }
        }
    }
}
