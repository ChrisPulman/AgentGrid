// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;

namespace AgentGrid.App.Services.Generation;

/// <summary>Validates destinations and keeps credentials out of stored requests and errors.</summary>
internal static partial class GenerationTransport
{
    /// <summary>Validates destination metadata without accessing credentials.</summary>
    /// <param name="target">The selected destination.</param>
    /// <returns>The validated URI.</returns>
    /// <exception cref="InvalidOperationException">The destination is invalid.</exception>
    private static Uri ValidateTarget(GenerationTarget target)
    {
        var endpoint = ValidateEndpoint(target.Endpoint);
        if (string.IsNullOrWhiteSpace(target.Model) || target.Model.Length > 256 || HasControl(target.Model))
        {
            throw new InvalidOperationException("Enter a valid provider model identifier of at most 256 characters.");
        }

        ValidateVariable(target.TokenVariable);
        return endpoint;
    }

    /// <summary>Allows TLS destinations or literal loopback HTTP without embedded credentials.</summary>
    /// <param name="value">The complete endpoint URL.</param>
    /// <returns>The validated URI.</returns>
    /// <exception cref="InvalidOperationException">The URL is unsafe or invalid.</exception>
    private static Uri ValidateEndpoint(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint)
            || !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Query) || !string.IsNullOrEmpty(endpoint.Fragment))
        {
            throw new InvalidOperationException("Enter a complete chat completions URL without credentials, query parameters, or fragments.");
        }

        var loopback = IPAddress.TryParse(endpoint.IdnHost.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
        if (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && loopback))
        {
            throw new InvalidOperationException("Use HTTPS for a remote provider or HTTP with a literal loopback address for a local provider.");
        }

        return endpoint;
    }

    /// <summary>Accepts only the dedicated generation credential namespace.</summary>
    /// <param name="variable">The optional environment variable name.</param>
    /// <exception cref="InvalidOperationException">The variable is outside the dedicated namespace or has invalid characters.</exception>
    private static void ValidateVariable(string variable)
    {
        if (variable.Length == 0)
        {
            return;
        }

        if (variable.Length > 128 || !variable.StartsWith("AGENTGRID_GENERATION_", StringComparison.Ordinal) || variable.Length == 21)
        {
            throw new InvalidOperationException("Use a variable starting with AGENTGRID_GENERATION_ or leave the token field empty.");
        }

        foreach (var character in variable)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                throw new InvalidOperationException("Enter an environment variable name for the token, never a token value.");
            }
        }
    }

    /// <summary>Detects characters unsafe in model identifiers and headers.</summary>
    /// <param name="value">The value to inspect.</param>
    /// <returns>Whether a control character occurs.</returns>
    private static bool HasControl(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Resolves the optional credential only immediately before sending.</summary>
    /// <param name="message">The outgoing message.</param>
    /// <param name="variable">The validated variable name.</param>
    /// <exception cref="InvalidOperationException">The variable has no usable credential value.</exception>
    private static void SetAuthorization(HttpRequestMessage message, string variable)
    {
        if (variable.Length == 0)
        {
            return;
        }

        var secret = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(secret) || secret.Length > 8192 || HasControl(secret))
        {
            throw new InvalidOperationException("The token environment variable is missing or invalid. Set it and restart AgentGrid before reviewing again.");
        }

        message.Headers.Authorization = new("Bearer", secret);
    }

    /// <summary>Maps status codes to diagnostics independent of provider body contents.</summary>
    /// <param name="status">The response HTTP status.</param>
    /// <exception cref="InvalidOperationException">The status indicates a failure or redirect.</exception>
    private static void EnsureSuccess(HttpStatusCode status)
    {
        var message = status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Provider authentication failed or expired. Update the token environment variable and review again.",
            HttpStatusCode.NotFound => "The provider endpoint or model was not found. Check both values and review again.",
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "The provider rejected the model or request format. Check the selected model and endpoint.",
            HttpStatusCode.TooManyRequests => "The provider rate limit was reached. Wait before reviewing and retrying.",
            >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest => "The provider requested a redirect. Enter the final endpoint explicitly and review again.",
            >= HttpStatusCode.BadRequest => "The provider failed to complete generation. Check its availability and review again.",
            _ => string.Empty,
        };
        if (message.Length != 0)
        {
            throw new InvalidOperationException(message);
        }
    }
}
