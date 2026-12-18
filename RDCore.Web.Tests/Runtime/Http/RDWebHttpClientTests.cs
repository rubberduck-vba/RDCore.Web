using Microsoft.Extensions.Time.Testing;
using RDCore.Web.Runtime.Http;
using System.Net;

namespace RDCore.Web.Tests.Runtime.Http;

/// <summary>
/// RDWeb's HTTP client (<see cref="RDWebHttpClient"/>), over a server in memory and a fake clock: what it sends, the redirects it follows, where a credential
/// goes, how a response is read, and how each failed exchange ends.
/// </summary>
[TestClass]
public sealed class RDWebHttpClientTests
{
    // a secret no other text has, so that finding it anywhere it should not be is news.
    private const string Secret = "sk_test_51Secret7RecognisableZ";

    public TestContext TestContext { get; set; } = null!;

    private readonly FakeTimeProvider _time = new();

    private static RDWebHttpOptions Options(params (string Name, RDWebHttpCredential Credential)[] credentials) => new()
    {
        Credentials = credentials.ToDictionary(entry => entry.Name, entry => entry.Credential),
    };

    private static RDWebHttpCredential Bearer(params string[] hosts) => new() { Secret = Secret, Hosts = hosts };

    private RDWebHttpClient Client(FakeHttpHandler handler, RDWebHttpOptions? options = null) => new(options ?? new RDWebHttpOptions(), handler, _time);

    private static RDWebHttpRequest Request(RDWebHttpClient client, string method, string url, string credential = "")
    {
        var request = client.Create(method, url, credential, out var number, out var detail);
        Assert.IsNotNull(request, $"{method} {url} is a request: error {number}, {detail}");
        return request;
    }

    private static RDWebHttpResponse Answered(RDWebHttpOutcome outcome)
    {
        Assert.IsNotNull(outcome.Response, $"the server answered: {outcome.Error} {outcome.Verbose}");
        return outcome.Response;
    }

    [TestMethod]
    [DataRow(200, "OK", true, DisplayName = "200 OK")]
    [DataRow(299, "", true, DisplayName = "299")]
    [DataRow(404, "Not Found", false, DisplayName = "404 Not Found")]
    [DataRow(500, "Internal Server Error", false, DisplayName = "500 Internal Server Error")]
    public void AStatus_IsData_TheResponseWithItsReasonHeadersAndText(int status, string reason, bool success)
    {
        using var client = Client(new FakeHttpHandler((_, _) =>
        {
            var response = FakeHttpHandler.Answer((HttpStatusCode)status, "{\"id\":7}", "application/json; charset=utf-8");
            response.ReasonPhrase = reason;
            response.Headers.TryAddWithoutValidation("X-Order-Trace", ["a1", "b2"]);
            return response;
        }));

        var response = Answered(client.Send(Request(client, "GET", "https://api.example.com/orders/7"), CancellationToken.None));

        Assert.AreEqual((status, reason, success), (response.StatusCode, response.ReasonPhrase, response.IsSuccessStatusCode));
        Assert.AreEqual("{\"id\":7}", response.Text);
        Assert.AreEqual("application/json; charset=utf-8", response.ContentType);
        Assert.AreEqual("a1, b2", response.Header("x-order-trace"), "a header by its name in any case, its values joined");
        Assert.AreEqual(string.Empty, response.Header("X-Absent"));
        CollectionAssert.IsSubsetOf(new[] { "X-Order-Trace: a1, b2", "Content-Type: application/json; charset=utf-8" }, response.AllHeaders.Split("\r\n"),
            "each header on a line of its own, the lines separated by vbCrLf");
    }

    [TestMethod]
    [DataRow(new byte[] { 0x63, 0x61, 0x66, 0xE9 }, "text/plain; charset=iso-8859-1", DisplayName = "its charset")]
    [DataRow(new byte[] { 0x63, 0x61, 0x66, 0xC3, 0xA9 }, "text/plain", DisplayName = "UTF-8 with no charset")]
    [DataRow(new byte[] { 0x63, 0x61, 0x66, 0xC3, 0xA9 }, "text/plain; charset=x-unknown", DisplayName = "UTF-8 for a charset .NET does not know")]
    [DataRow(new byte[] { 0x63, 0x61, 0x66, 0xE9 }, "text/plain; charset=windows-1252", DisplayName = "a Windows code page")]
    [DataRow(new byte[] { 0x63, 0x61, 0x66, 0xE9 }, "text/html; charset=\"Windows-1252\"", DisplayName = "a Windows code page, quoted, in any case")]
    [DataRow(new byte[] { 0x63, 0x61, 0x66, 0xC3, 0xA9 }, "text/plain; charset=utf-7", DisplayName = "UTF-8 for a charset .NET does not support")]
    [DataRow(new byte[] { 0xFF, 0xFE, 0x63, 0x00, 0x61, 0x00, 0x66, 0x00, 0xE9, 0x00 }, "text/plain; charset=utf-8", DisplayName = "its byte order mark first")]
    public void AResponsesText_IsDecodedByItsByteOrderMark_ElseItsCharset_ElseAsUtf8(byte[] content, string contentType)
    {
        using var client = Client(new FakeHttpHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
            response.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            return response;
        }));

        Assert.AreEqual("café", Answered(client.Send(Request(client, "GET", "https://api.example.com/"), CancellationToken.None)).Text);
    }

    [TestMethod]
    public void ARequest_IsSentWithItsMethodHeadersAndTextBody_AsUtf8_WithTheClientsUserAgent()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK));
        using var client = Client(handler);
        var request = Request(client, "PATCH", "https://api.example.com/orders/7");
        Assert.IsNull(request.SetHeader("Idempotency-Key", "first"));
        Assert.IsNull(request.SetHeader("idempotency-key", "order-7"), "a header replaces the one of its name in any case");
        Assert.IsNull(request.SetText("{\"note\":\"café\"}", "application/json"));

        Answered(client.Send(request, CancellationToken.None));

        var sent = handler.Requests.Single();
        Assert.AreEqual(("PATCH", "https://api.example.com/orders/7"), (sent.Method, sent.Url.AbsoluteUri));
        Assert.AreEqual("order-7", sent.Headers["Idempotency-Key"]);
        Assert.AreEqual("{\"note\":\"café\"}", sent.Body);
        Assert.AreEqual("application/json", sent.Headers["Content-Type"]);
        StringAssert.StartsWith(sent.Headers["User-Agent"], "RDCore.Web/");
    }

    [TestMethod]
    public void TheCodesUserAgentAndContentType_ReplaceTheClients_AndAContentHeaderIsNotSentWithoutABody()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK));
        using var client = Client(handler);
        var withBody = Request(client, "POST", "https://api.example.com/notes");
        Assert.IsNull(withBody.SetHeader("User-Agent", "Shop/1.0"));
        Assert.IsNull(withBody.SetText("hello"));
        Assert.IsNull(withBody.SetHeader("Content-Type", "text/markdown"));
        var withoutBody = Request(client, "GET", "https://api.example.com/notes");
        Assert.IsNull(withoutBody.SetHeader("Content-Type", "text/markdown"));

        Answered(client.Send(withBody, CancellationToken.None));
        Answered(client.Send(withoutBody, CancellationToken.None));

        Assert.AreEqual(("Shop/1.0", "text/markdown"), (handler.Requests[0].Headers["User-Agent"], handler.Requests[0].Headers["Content-Type"]));
        Assert.IsFalse(handler.Requests[1].Headers.ContainsKey("Content-Type"), "a content header goes with a body");
    }

    [TestMethod]
    public void FormFields_AreSentPercentEncoded_InTheOrderTheyWereAdded_RepeatedNamesKept()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK));
        using var client = Client(handler);
        var request = Request(client, "POST", "https://api.stripe.com/v1/checkout/sessions");
        Assert.IsNull(request.AddFormField("mode", "subscription"));
        Assert.IsNull(request.AddFormField("line_items[0][price]", "price_1 2"));
        Assert.IsNull(request.AddFormField("expand[]", "a"));
        Assert.IsNull(request.AddFormField("expand[]", "b&c=é"));

        Answered(client.Send(request, CancellationToken.None));

        var sent = handler.Requests.Single();
        Assert.AreEqual("application/x-www-form-urlencoded", sent.Headers["Content-Type"]);
        Assert.AreEqual("mode=subscription&line_items%5B0%5D%5Bprice%5D=price_1%202&expand%5B%5D=a&expand%5B%5D=b%26c%3D%C3%A9", sent.Body);
    }

    [TestMethod]
    public void ABody_IsTextOrFormFields_NeverBoth()
    {
        using var client = Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)));
        var form = Request(client, "POST", "https://api.example.com/");
        var text = Request(client, "POST", "https://api.example.com/");
        Assert.IsNull(form.AddFormField("a", "1"));
        Assert.IsNull(text.SetText("one"));

        Assert.IsNotNull(form.SetText("two"), "a form's body cannot become text");
        Assert.IsNotNull(text.AddFormField("a", "1"), "a text body cannot take a field");
        Assert.IsNotNull(form.AddFormField(string.Empty, "1"), "a field has a name");
        Assert.IsNull(text.SetText("three"), "text replaces text");
        Assert.AreEqual("three", text.Text);
    }

    [TestMethod]
    [DataRow("Authorization", "Bearer mine", DisplayName = "Authorization")]
    [DataRow("proxy-authorization", "Basic x", DisplayName = "Proxy-Authorization, in any case")]
    [DataRow("Cookie", "session=1", DisplayName = "Cookie")]
    [DataRow("Content-Length", "3", DisplayName = "Content-Length")]
    [DataRow("Transfer-Encoding", "chunked", DisplayName = "Transfer-Encoding")]
    [DataRow("Stripe-Key", "x", DisplayName = "the request's header credential's")]
    [DataRow("Bad Name", "x", DisplayName = "a name that is not a token")]
    [DataRow("X-Note", "line\r\nInjected: yes", DisplayName = "a value with a line break")]
    [DataRow("X-Note", "café", DisplayName = "a value that is not ASCII")]
    public void AHeader_TheClientOwnsOrThatCannotBeSent_IsRefused(string name, string value)
    {
        using var client = Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)),
            Options(("Keyed", new RDWebHttpCredential { Kind = RDWebHttpCredentialKind.Header, HeaderName = "Stripe-Key", Secret = Secret, Hosts = ["api.example.com"] })));
        var request = Request(client, "GET", "https://api.example.com/", "Keyed");

        Assert.IsNotNull(request.SetHeader(name, value));
        Assert.IsEmpty(request.Headers);
    }

    [TestMethod]
    [DataRow("GET", "api.example.com/orders", DisplayName = "a relative URL")]
    [DataRow("GET", "ftp://api.example.com/orders", DisplayName = "an ftp URL")]
    [DataRow("GET", "file:///etc/passwd", DisplayName = "a file URL")]
    [DataRow("GET", "", DisplayName = "no URL")]
    [DataRow("GE T", "https://api.example.com/", DisplayName = "a method with a space")]
    [DataRow("", "https://api.example.com/", DisplayName = "no method")]
    public void AMethodOrUrl_ThatIsNotOne_IsError5(string method, string url)
    {
        using var client = Client(new FakeHttpHandler((_, _) => throw new AssertFailedException("nothing is sent")));

        Assert.IsNull(client.Create(method, url, string.Empty, out var number, out _));
        Assert.AreEqual(5, number);
    }

    [TestMethod]
    [DataRow(RDWebHttpCredentialKind.Bearer, "Authorization", "Bearer " + Secret, DisplayName = "Bearer")]
    [DataRow(RDWebHttpCredentialKind.Basic, "Authorization", "Basic YXBpOnNrX3Rlc3RfNTFTZWNyZXQ3UmVjb2duaXNhYmxlWg==", DisplayName = "Basic, user api")]
    [DataRow(RDWebHttpCredentialKind.Header, "X-Api-Key", Secret, DisplayName = "Header X-Api-Key")]
    public void ACredential_IsAddedToARequestToAHostItLists_AsItsKindSays(RDWebHttpCredentialKind kind, string header, string value)
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK));
        using var client = Client(handler, Options(("Shop", new RDWebHttpCredential
        {
            Kind = kind, Secret = Secret, User = "api", HeaderName = "X-Api-Key", Hosts = ["API.Example.com"],
        })));

        Answered(client.Send(Request(client, "GET", "https://api.example.com/v1/me", "shop"), CancellationToken.None));

        Assert.AreEqual(value, handler.Requests.Single().Headers[header], "named in any case, its host in any case");
    }

    [TestMethod]
    public void ACredential_ForAHostItDoesNotList_OrOverHttp_IsError70_AndAnUnknownOneError5_EachNamingNoSecret()
    {
        using var client = Client(new FakeHttpHandler((_, _) => throw new AssertFailedException("nothing is sent")),
            Options(("Stripe", Bearer("api.stripe.com"))));

        Assert.IsNull(client.Create("GET", "https://evil.example.com/", "Stripe", out var otherHost, out var otherDetail));
        Assert.IsNull(client.Create("GET", "http://api.stripe.com/", "Stripe", out var overHttp, out var httpDetail));
        Assert.IsNull(client.Create("GET", "https://api.stripe.com/", "Strype", out var unknown, out _));

        Assert.AreEqual((70, 70, 5), (otherHost, overHttp, unknown));
        StringAssert.Contains(otherDetail, "'Stripe'");
        StringAssert.Contains(otherDetail, "evil.example.com");
        Assert.IsFalse(otherDetail.Contains(Secret) || httpDetail.Contains(Secret), "an error never shows the secret");
    }

    [TestMethod]
    [DataRow(301, "GET", false, DisplayName = "301 becomes a GET with no body")]
    [DataRow(302, "GET", false, DisplayName = "302 becomes a GET with no body")]
    [DataRow(303, "GET", false, DisplayName = "303 becomes a GET with no body")]
    [DataRow(307, "POST", true, DisplayName = "307 keeps the method and the body")]
    [DataRow(308, "POST", true, DisplayName = "308 keeps the method and the body")]
    public void ARedirect_IsFollowed_AsItsStatusSays_WithTheCodesHeaders(int status, string method, bool withBody)
    {
        var handler = new FakeHttpHandler((request, _) => request.RequestUri!.AbsolutePath == "/start"
            ? FakeHttpHandler.Redirect((HttpStatusCode)status, "/next?page=2")
            : FakeHttpHandler.Answer(HttpStatusCode.OK, "arrived"));
        using var client = Client(handler);
        var request = Request(client, "POST", "https://api.example.com/start");
        Assert.IsNull(request.SetText("payload"));
        Assert.IsNull(request.SetHeader("X-Trace", "t1"));

        var response = Answered(client.Send(request, CancellationToken.None));

        Assert.AreEqual("arrived", response.Text);
        var next = handler.Requests[1];
        Assert.AreEqual(("https://api.example.com/next?page=2", method), (next.Url.AbsoluteUri, next.Method), "a relative location, from the URL");
        Assert.AreEqual(withBody ? "payload" : null, next.Body);
        Assert.AreEqual("t1", next.Headers["X-Trace"], "the code's own headers go on every hop");
    }

    [TestMethod]
    public void ARedirect_CarriesTheCredential_OnlyToAHostItLists()
    {
        var handler = new FakeHttpHandler((request, _) => request.RequestUri!.Host switch
        {
            "api.stripe.com" when request.RequestUri.AbsolutePath == "/away" => FakeHttpHandler.Redirect(HttpStatusCode.Found, "https://files.example.com/f"),
            "api.stripe.com" => FakeHttpHandler.Redirect(HttpStatusCode.TemporaryRedirect, "/away"),
            _ => FakeHttpHandler.Answer(HttpStatusCode.OK),
        });
        using var client = Client(handler, Options(("Stripe", Bearer("api.stripe.com"))));
        var request = Request(client, "GET", "https://api.stripe.com/start", "Stripe");
        Assert.IsNull(request.SetHeader("X-Trace", "t1"));

        Answered(client.Send(request, CancellationToken.None));

        Assert.AreEqual(3, handler.Requests.Count);
        Assert.AreEqual("Bearer " + Secret, handler.Requests[1].Headers["Authorization"], "a hop to a listed host carries it");
        Assert.IsFalse(handler.Requests[2].Headers.ContainsKey("Authorization"), "a hop to another host does not");
        Assert.AreEqual("t1", handler.Requests[2].Headers["X-Trace"]);
    }

    [TestMethod]
    public void ARedirect_FromHttpsToHttp_IsNotFollowed_ItsResponseIsTheAnswer()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Redirect(HttpStatusCode.Found, "http://api.example.com/plain"));
        using var client = Client(handler);

        var response = Answered(client.Send(Request(client, "GET", "https://api.example.com/"), CancellationToken.None));

        Assert.AreEqual((302, "http://api.example.com/plain"), (response.StatusCode, response.Header("Location")));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public void Redirects_AreFollowedFiveTimesAtMost_TheSixthRedirectIsTheAnswer()
    {
        var handler = new FakeHttpHandler((request, _)
            => FakeHttpHandler.Redirect(HttpStatusCode.Found, $"/hop{int.Parse(request.RequestUri!.AbsolutePath[4..]) + 1}"));
        using var client = Client(handler);

        var response = Answered(client.Send(Request(client, "GET", "https://api.example.com/hop0"), CancellationToken.None));

        Assert.AreEqual((302, "/hop6"), (response.StatusCode, response.Header("Location")));
        Assert.HasCount(RDWebHttpClient.MaxRedirects + 1, handler.Requests);
    }

    [TestMethod]
    [DataRow(HttpRequestError.NameResolutionError, "httpNameNotResolved", DisplayName = "name not resolved")]
    [DataRow(HttpRequestError.ConnectionError, "httpCannotConnect", DisplayName = "connection refused")]
    [DataRow(HttpRequestError.ProxyTunnelError, "httpCannotConnect", DisplayName = "proxy tunnel")]
    [DataRow(HttpRequestError.UserAuthenticationError, "httpCannotConnect", DisplayName = "proxy authentication")]
    [DataRow(HttpRequestError.SecureConnectionError, "httpSecureFailure", DisplayName = "TLS")]
    [DataRow(HttpRequestError.ResponseEnded, "httpConnectionDropped", DisplayName = "response ended")]
    [DataRow(HttpRequestError.Unknown, "httpConnectionDropped", DisplayName = "unknown")]
    [DataRow(HttpRequestError.InvalidResponse, "httpInvalidResponse", DisplayName = "invalid response")]
    [DataRow(HttpRequestError.HttpProtocolError, "httpInvalidResponse", DisplayName = "protocol error")]
    [DataRow(HttpRequestError.VersionNegotiationError, "httpInvalidResponse", DisplayName = "version negotiation")]
    [DataRow(HttpRequestError.ExtendedConnectNotSupported, "httpInvalidResponse", DisplayName = "extended connect")]
    [DataRow(HttpRequestError.ConfigurationLimitExceeded, "httpResponseTooLarge", DisplayName = "a limit")]
    public void AFailedExchange_IsItsHttpError(HttpRequestError failure, string error)
    {
        using var client = Client(new FakeHttpHandler((_, _) => throw new HttpRequestException(failure, "it failed")),
            Options(("Stripe", Bearer("api.stripe.com"))));

        var outcome = client.Send(Request(client, "POST", "https://api.stripe.com/v1/x", "Stripe"), CancellationToken.None);

        Assert.AreEqual(error, outcome.Error?.ToString());
        Assert.IsFalse(outcome.IsCancelled);
        StringAssert.Contains(outcome.Verbose, "POST https://api.stripe.com/v1/x");
        Assert.DoesNotContain(Secret, outcome.Verbose);
    }

    // a key in a URL's query or user info goes to the server, and never into a failed call's text, which a log keeps.
    [TestMethod]
    public void AFailedExchangesText_GivesTheUrlWithoutItsUserInfoOrQuery()
    {
        using var client = Client(new FakeHttpHandler((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        var outcome = client.Send(Request(client, "GET", "https://ann:pa55word@api.example.com:8443/v1/maps?key=AIzaQueryKey9&q=x"), CancellationToken.None);

        StringAssert.Contains(outcome.Verbose, "GET https://api.example.com:8443/v1/maps:");
        foreach (var hidden in new[] { "AIzaQueryKey9", "pa55word", "ann", "?" })
        {
            Assert.DoesNotContain(hidden, outcome.Verbose);
        }
    }

    [TestMethod]
    public void AResponseLargerThanTheLimit_IsHttpResponseTooLarge()
    {
        using var client = Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK, "0123456789A")),
            new RDWebHttpOptions { MaxResponseBytes = 10 });
        using var exact = Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK, "0123456789")),
            new RDWebHttpOptions { MaxResponseBytes = 10 });

        Assert.AreEqual(HttpError.httpResponseTooLarge, client.Send(Request(client, "GET", "https://api.example.com/"), CancellationToken.None).Error);
        Assert.AreEqual("0123456789", Answered(exact.Send(Request(exact, "GET", "https://api.example.com/"), CancellationToken.None)).Text);
    }

    // a server that waits until the call is cancelled: the test is told when the request has reached it.
    private static FakeHttpHandler Hanging(ManualResetEventSlim reached) => new((_, cancellationToken) =>
    {
        reached.Set();
        cancellationToken.WaitHandle.WaitOne();
        throw new TaskCanceledException("the request was cancelled", null, cancellationToken);
    });

    [TestMethod]
    public async Task TheRequestsOwnTimeout_IsHttpTimeout()
    {
        using var reached = new ManualResetEventSlim();
        using var client = Client(Hanging(reached), new RDWebHttpOptions { DefaultTimeoutMs = 2500 });
        var request = Request(client, "GET", "https://api.example.com/slow");

        var sending = Task.Run(() => client.Send(request, CancellationToken.None), TestContext.CancellationToken);
        reached.Wait(TestContext.CancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(2500));
        var outcome = await sending;

        Assert.AreEqual(HttpError.httpTimeout, outcome.Error);
        StringAssert.Contains(outcome.Verbose, "2500 ms");
    }

    [TestMethod]
    public async Task TheRunsCancellation_EndsTheCallAsCancelled_AndATimeoutOf0LeavesItToTheRun()
    {
        using var reached = new ManualResetEventSlim();
        using var run = new CancellationTokenSource();
        using var client = Client(Hanging(reached));
        var request = Request(client, "GET", "https://api.example.com/slow");
        request.TimeoutMs = 0;

        var sending = Task.Run(() => client.Send(request, run.Token), TestContext.CancellationToken);
        reached.Wait(TestContext.CancellationToken);
        _time.Advance(TimeSpan.FromDays(1));
        await run.CancelAsync();
        var outcome = await sending;

        Assert.IsTrue(outcome.IsCancelled, $"the run's cancellation, not a timeout: {outcome.Error}");
        Assert.IsNull(outcome.Response);
    }

    [TestMethod]
    public void ACredential_PrintsItsNameKindAndHosts_NeverItsSecret_AndSoDoTheOptions()
    {
        using var client = Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)),
            Options(("Stripe", Bearer("api.stripe.com"))));
        var request = Request(client, "GET", "https://api.stripe.com/", "Stripe");

        var printed = $"{request.Credential} {Options(("Stripe", Bearer("api.stripe.com")))}";

        StringAssert.Contains(printed, "Stripe (Bearer, api.stripe.com)");
        Assert.DoesNotContain(Secret, printed);
    }

    [TestMethod]
    [DataRow("", "api.stripe.com", RDWebHttpCredentialKind.Bearer, "", "", DisplayName = "no secret")]
    [DataRow(Secret + "\n", "api.stripe.com", RDWebHttpCredentialKind.Bearer, "", "", DisplayName = "a secret with a line break")]
    [DataRow(Secret, "", RDWebHttpCredentialKind.Bearer, "", "", DisplayName = "no host")]
    [DataRow(Secret, "api.stripe.com:443", RDWebHttpCredentialKind.Bearer, "", "", DisplayName = "a host with a port")]
    [DataRow(Secret, "https://api.stripe.com", RDWebHttpCredentialKind.Bearer, "", "", DisplayName = "a URL as a host")]
    [DataRow(Secret, "api.stripe.com", RDWebHttpCredentialKind.Basic, "", "", DisplayName = "Basic with no user")]
    [DataRow(Secret, "api.stripe.com", RDWebHttpCredentialKind.Header, "", "", DisplayName = "Header with no name")]
    [DataRow(Secret, "api.stripe.com", RDWebHttpCredentialKind.Header, "", "Content-Length", DisplayName = "Header Content-Length")]
    public void ACredentialThatCannotBeSent_FailsTheClient_NamingItAndNotItsSecret(string secret, string host, RDWebHttpCredentialKind kind, string user,
        string headerName)
    {
        var options = Options(("Stripe", new RDWebHttpCredential
        {
            Secret = secret, Hosts = host.Length == 0 ? [] : [host], Kind = kind, User = user, HeaderName = headerName,
        }));

        var exception = Assert.ThrowsExactly<ArgumentException>(() => Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)), options));

        StringAssert.Contains(exception.Message, "Stripe");
        Assert.DoesNotContain(Secret, exception.Message);
    }

    [TestMethod]
    public void AnOptionOutOfItsRange_FailsTheClient()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)),
            new RDWebHttpOptions { DefaultTimeoutMs = -1 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)),
            new RDWebHttpOptions { MaxResponseBytes = 0 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)),
            new RDWebHttpOptions { MaxResponseBytes = (long)int.MaxValue + 1 }));
    }

    [TestMethod]
    [DataRow("abcXYZ019-._~", "abcXYZ019-._~", DisplayName = "unreserved characters as they are")]
    [DataRow("a b+c&d=e/f?g#h", "a%20b%2Bc%26d%3De%2Ff%3Fg%23h", DisplayName = "the rest as %XX")]
    [DataRow("café ☕", "caf%C3%A9%20%E2%98%95", DisplayName = "UTF-8 bytes")]
    [DataRow("", "", DisplayName = "nothing")]
    public void UrlEncode_PercentEncodesTheUtf8Bytes_ButUnreservedCharacters(string text, string encoded)
        => Assert.AreEqual(encoded, RDWebHttpSyntax.UrlEncode(text));

    // a VBA string can hold a lone surrogate (ChrW(&HD800)); a data row cannot carry one intact, so the string is made here.
    [TestMethod]
    public void UrlEncode_WritesALoneSurrogate_AsTheUtf8OfUPlusFFFD()
        => Assert.AreEqual("%EF%BF%BDx", RDWebHttpSyntax.UrlEncode(new string([(char)0xD800, 'x'])));

    [TestMethod]
    public void ARequestsTimeout_IsTheDefault_UnlessTheCodeSetsIt()
    {
        using var client = Client(new FakeHttpHandler((_, _) => FakeHttpHandler.Answer(HttpStatusCode.OK)), new RDWebHttpOptions { DefaultTimeoutMs = 1234 });

        Assert.AreEqual(1234, Request(client, "GET", "https://api.example.com/").TimeoutMs);
        Assert.AreEqual(10000, new RDWebHttpOptions().DefaultTimeoutMs, "10 s by default");
    }

    // the client's own text, never the secret: a recognisable secret is in no request the client sends to a host the credential does not list.
    [TestMethod]
    public void TheSecret_IsInNoRequestToAnotherHost_NorInTheResponse()
    {
        var handler = new FakeHttpHandler((request, _) => request.RequestUri!.Host == "api.stripe.com"
            ? FakeHttpHandler.Redirect(HttpStatusCode.SeeOther, "https://elsewhere.example.com/")
            : FakeHttpHandler.Answer(HttpStatusCode.OK, "done"));
        using var client = Client(handler, Options(("Stripe", Bearer("api.stripe.com"))));

        var response = Answered(client.Send(Request(client, "GET", "https://api.stripe.com/", "Stripe"), CancellationToken.None));

        var elsewhere = handler.Requests.Single(sent => sent.Url.Host == "elsewhere.example.com");
        Assert.IsFalse(elsewhere.Headers.Values.Any(value => value.Contains(Secret)), "no header to another host carries it");
        Assert.DoesNotContain(Secret, response.AllHeaders + response.Text);
    }
}
