using System.Net;
using MahantInv.Web.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MahantInv.Web.Tests;

public class GoogleCaptchaServiceTests
{
    private sealed class FakeGoogle : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public string? LastBody;
        public int Calls;
        public FakeGoogle(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return _respond(request);
        }
    }

    private static FakeGoogle Replies(string json) =>
        new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });

    private static GoogleCaptchaService Service(FakeGoogle google, Action<GoogleCaptchaOptions>? configure = null)
    {
        var options = new GoogleCaptchaOptions { Enabled = true, SiteKey = "site", SecretKey = "secret", MinimumScore = 0.5 };
        configure?.Invoke(options);
        return new GoogleCaptchaService(new HttpClient(google), Options.Create(options), NullLogger<GoogleCaptchaService>.Instance);
    }

    [Fact]
    public async Task Passes_a_valid_human_token_and_posts_the_secret_as_form_data()
    {
        var google = Replies("""{"success":true,"score":0.9,"action":"login","hostname":"localhost"}""");
        var result = await Service(google).VerifyAsync("tok+en/=", "login", "1.2.3.4");

        Assert.True(result.Passed);
        Assert.Equal(0.9, result.Score);
        Assert.Equal("secret=secret&response=tok%2Ben%2F%3D&remoteip=1.2.3.4", google.LastBody);
    }

    [Theory]
    [InlineData("""{"success":false,"error-codes":["invalid-input-response"]}""", "invalid-token")]
    [InlineData("""{"success":true,"score":0.2,"action":"login"}""", "low-score")]
    [InlineData("""{"success":true,"score":0.9,"action":"submit"}""", "action-mismatch")]
    [InlineData("""not json""", "verify-unavailable")]
    public async Task Rejects_bad_tokens(string googleReply, string reason)
    {
        var result = await Service(Replies(googleReply)).VerifyAsync("token", "login");
        Assert.False(result.Passed);
        Assert.Equal(reason, result.Reason);
    }

    [Fact]
    public async Task Rejects_a_missing_token_without_calling_google()
    {
        var google = Replies("{}");
        var result = await Service(google).VerifyAsync("", "login");
        Assert.False(result.Passed);
        Assert.Equal("missing-token", result.Reason);
        Assert.Equal(0, google.Calls);
    }

    [Fact]
    public async Task Fails_closed_when_google_is_unreachable()
    {
        var google = new FakeGoogle(_ => throw new HttpRequestException("offline"));
        var result = await Service(google).VerifyAsync("token", "login");
        Assert.False(result.Passed);
        Assert.Equal("verify-unavailable", result.Reason);

        var serverError = new FakeGoogle(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        Assert.False((await Service(serverError).VerifyAsync("token", "login")).Passed);
    }

    [Fact]
    public async Task Skips_verification_when_disabled_or_secret_missing()
    {
        var google = Replies("{}");
        Assert.True((await Service(google, o => o.Enabled = false).VerifyAsync(null!, "login")).Passed);

        var noSecret = Service(google, o => o.SecretKey = "");
        Assert.False(noSecret.Options.IsActive);   // the login page then doesn't load the script either
        Assert.Equal("not-configured", (await noSecret.VerifyAsync(null!, "login")).Reason);
        Assert.Equal(0, google.Calls);
    }
}
