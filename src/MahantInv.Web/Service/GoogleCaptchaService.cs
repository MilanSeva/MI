using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    /// <summary>appsettings "GoogleReCaptcha" section. Keep SecretKey out of source control (user secrets / environment variable).</summary>
    public class GoogleCaptchaOptions
    {
        public const string Section = "GoogleReCaptcha";

        public bool Enabled { get; set; } = true;
        /// <summary>Public site key used by the browser.</summary>
        public string SiteKey { get; set; }
        /// <summary>Private key used for server-side verification. Set via user secrets or GoogleReCaptcha__SecretKey.</summary>
        public string SecretKey { get; set; }
        /// <summary>reCAPTCHA v3 score from 0.0 (bot) to 1.0 (human); lower scores are rejected.</summary>
        public double MinimumScore { get; set; } = 0.5;

        /// <summary>The browser loads the script and sends a token only when this is true.</summary>
        public bool IsActive => Enabled && !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(SecretKey);
    }

    public record CaptchaResult(bool Passed, string Reason, double? Score = null)
    {
        public static CaptchaResult Pass(double? score = null, string reason = "ok") => new(true, reason, score);
        public static CaptchaResult Fail(string reason, double? score = null) => new(false, reason, score);
    }

    /// <summary>Server-side verification of reCAPTCHA v3 tokens (https://developers.google.com/recaptcha/docs/v3).</summary>
    public class GoogleCaptchaService
    {
        private const string VerifyUrl = "https://www.google.com/recaptcha/api/siteverify";
        private readonly HttpClient _httpClient;
        private readonly GoogleCaptchaOptions _options;
        private readonly ILogger<GoogleCaptchaService> _logger;

        public GoogleCaptchaService(HttpClient httpClient, IOptions<GoogleCaptchaOptions> options, ILogger<GoogleCaptchaService> logger)
        {
            _httpClient = httpClient;
            _options = options.Value;
            _logger = logger;
        }

        public GoogleCaptchaOptions Options => _options;

        /// <summary>
        /// Checks the token with Google: it must be valid, issued for <paramref name="expectedAction"/>,
        /// and score at least MinimumScore. Fails closed if Google can't be reached.
        /// </summary>
        public async Task<CaptchaResult> VerifyAsync(string token, string expectedAction, string remoteIp = null)
        {
            if (!_options.Enabled)
            {
                return CaptchaResult.Pass(reason: "disabled");
            }
            if (!_options.IsActive)
            {
                // Misconfiguration must not lock everyone out of the app, but it must be visible
                _logger.LogError("reCAPTCHA is enabled but {Section}:SiteKey or {Section}:SecretKey is not set; login is NOT protected.", GoogleCaptchaOptions.Section, GoogleCaptchaOptions.Section);
                return CaptchaResult.Pass(reason: "not-configured");
            }
            if (string.IsNullOrWhiteSpace(token))
            {
                return CaptchaResult.Fail("missing-token");
            }

            GoogleVerifyResponse response;
            try
            {
                var form = new Dictionary<string, string> { ["secret"] = _options.SecretKey, ["response"] = token };
                if (!string.IsNullOrWhiteSpace(remoteIp)) form["remoteip"] = remoteIp;
                using var httpResponse = await _httpClient.PostAsync(VerifyUrl, new FormUrlEncodedContent(form));
                httpResponse.EnsureSuccessStatusCode();
                response = JsonSerializer.Deserialize<GoogleVerifyResponse>(await httpResponse.Content.ReadAsStringAsync());
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogError(e, "reCAPTCHA verification request failed");
                return CaptchaResult.Fail("verify-unavailable");
            }

            if (response == null || !response.Success)
            {
                _logger.LogWarning("reCAPTCHA rejected token: {Errors}", string.Join(",", response?.ErrorCodes ?? Array.Empty<string>()));
                return CaptchaResult.Fail("invalid-token");
            }
            if (!string.Equals(response.Action, expectedAction, StringComparison.Ordinal))
            {
                _logger.LogWarning("reCAPTCHA action mismatch: expected {Expected}, got {Actual}", expectedAction, response.Action);
                return CaptchaResult.Fail("action-mismatch", response.Score);
            }
            if (response.Score < _options.MinimumScore)
            {
                _logger.LogWarning("reCAPTCHA score {Score} below {Minimum} for host {Host}", response.Score, _options.MinimumScore, response.Hostname);
                return CaptchaResult.Fail("low-score", response.Score);
            }
            return CaptchaResult.Pass(response.Score);
        }

        private sealed class GoogleVerifyResponse
        {
            [JsonPropertyName("success")] public bool Success { get; set; }
            [JsonPropertyName("score")] public double Score { get; set; }
            [JsonPropertyName("action")] public string Action { get; set; }
            [JsonPropertyName("challenge_ts")] public string ChallengeTs { get; set; }
            [JsonPropertyName("hostname")] public string Hostname { get; set; }
            [JsonPropertyName("error-codes")] public string[] ErrorCodes { get; set; }
        }
    }
}
