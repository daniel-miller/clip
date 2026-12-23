using System.Net;
using System.Text;

using Clip.Api.Operators;

using Microsoft.Extensions.Logging.Abstractions;

namespace Clip.Api.Tests;

/// <summary>What Clip believes of a broker's answer, with the broker's end of the call stood in for.</summary>
public sealed class TicketRedeemerTests
{
    [Fact]
    public async Task The_address_is_the_one_the_broker_signed_in()
    {
        var broker = new Broker("""{ "company": "ACME", "user": { "email": " ana@example.org " } }""");

        Assert.Equal("ana@example.org", await Redeemer(broker).RedeemAsync("a-ticket"));

        Assert.Equal("https://idp.example.org/tickets/redeem", broker.Asked!.RequestUri!.AbsoluteUri);
        Assert.Equal("clip-test", Assert.Single(broker.Asked.Headers.GetValues("X-Audience")));
        Assert.Equal("acme-secret", Assert.Single(broker.Asked.Headers.GetValues("X-Api-Key")));
    }

    [Theory]
    [InlineData("""{ "company": "globex", "user": { "email": "ana@example.org" } }""")]
    [InlineData("""{ "user": { "email": "ana@example.org" } }""")]
    [InlineData("""{ "company": "acme", "user": { "email": " " } }""")]
    [InlineData("""{ "company": "acme" }""")]
    [InlineData("not json")]
    public async Task Another_companys_ticket_or_one_that_names_nobody_is_not_believed(string answer) =>
        Assert.Null(await Redeemer(new Broker(answer)).RedeemAsync("a-ticket"));

    [Fact]
    public async Task A_ticket_the_broker_refuses_is_nobody() =>
        Assert.Null(await Redeemer(new Broker(
            """{ "company": "acme", "user": { "email": "ana@example.org" } }""",
            HttpStatusCode.Unauthorized)).RedeemAsync("a-ticket"));

    private static TicketRedeemer Redeemer(Broker broker) =>
        new(broker, OperatorSessionTests.OneCompany(), NullLogger<TicketRedeemer>.Instance);

    private sealed class Broker(string answer, HttpStatusCode status = HttpStatusCode.OK)
        : HttpMessageHandler, IHttpClientFactory
    {
        public HttpRequestMessage? Asked { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(answer, Encoding.UTF8, "application/json")
            });
        }
    }
}
