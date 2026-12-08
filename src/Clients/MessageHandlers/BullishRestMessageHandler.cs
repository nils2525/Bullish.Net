using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CryptoExchange.Net.Converters.SystemTextJson;
using CryptoExchange.Net.Converters.SystemTextJson.MessageHandlers;
using CryptoExchange.Net.Objects;
using CryptoExchange.Net.Objects.Errors;

namespace Bullish.Net.Clients.MessageHandlers
{
    internal class BullishRestMessageHandler : JsonRestMessageHandler
    {
        /// <inheritdoc />
        public override JsonSerializerOptions Options { get; } = SerializerOptions.WithConverters(BullishExchange.SerializerContext);

        /// <inheritdoc />
        public override async ValueTask<Error> ParseErrorResponse(int httpStatusCode, HttpResponseHeaders responseHeaders, Stream responseStream)
        {
            var (parseError, document) = await GetJsonDocument(responseStream).ConfigureAwait(false);
            if (parseError != null)
                return parseError;

            using (document)
            {
                var response = document!.RootElement;
                var code = response.TryGetProperty("errorCode", out var codeProp) || response.TryGetProperty("code", out codeProp)
                    ? codeProp.ValueKind == JsonValueKind.String ? codeProp.GetString() : codeProp.GetRawText()
                    : null;
                var message = response.TryGetProperty("message", out var messageProp) || response.TryGetProperty("errorCodeName", out messageProp)
                    ? messageProp.GetString()
                    : null;
                return new ServerError(code ?? String.Empty, new ErrorInfo(ErrorType.Unknown, message ?? String.Empty), null);
            }
        }
    }
}
