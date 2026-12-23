# 10.0 HTTP Client

The RDWeb library's `HttpClient` module calls other web services over HTTP and HTTPS: a payment provider, a code host's API, any JSON or form endpoint. A
request is made, sent, and gives the server's response. The names follow .NET's `System.Net.Http`: the module `HttpClient`, the classes
`HttpRequestMessage` and `HttpResponseMessage`. It is an RD-VBA addition with no MS-VBAL counterpart.

```vba
Set request = HttpClient.CreateRequest("POST", "https://api.stripe.com/v1/checkout/sessions", "Stripe")
request.AddFormField "mode", "subscription"
request.AddFormField "line_items[0][price]", priceId
request.SetHeader "Idempotency-Key", orderId
Set response = HttpClient.Send(request)
If response.IsSuccessStatusCode Then Set checkout = JsonValue.Deserialize(response.Text)
```

JSON goes through the `RDJson` library ([§8.5](rdweb.8.0.json-values.md#85-the-rdjson-library)): `request.SetText JsonValue.Serialize(order),
"application/json"` sends a value, and `JsonValue.Deserialize(response.Text)` reads one.

---
## 10.1 Requests

|Member|Signature|Rule|
|---|---|---|
|`HttpClient.CreateRequest`|`(Method As String, Url As String, Optional Credential As String) As HttpRequestMessage`|The method is an HTTP token (`GET`, `POST`, `PATCH`), sent as written. The URL is an absolute `http` or `https` URL. `Credential` names a credential of the host ([§10.4](#104-credentials)).|
|`HttpRequestMessage.Method`, `.Url`|`Property Get ... As String`|As given.|
|`HttpRequestMessage.Timeout`|`Property Get`, `Property Let ... As Long`|Milliseconds, redirects included: `RDWeb:Http:DefaultTimeoutMs` until the code sets it, 10000 by default. `0` leaves the call to the run's deadline.|
|`HttpRequestMessage.SetHeader`|`(Name As String, Value As String)`|Sets a header, replacing one of the same name in any case. A content header, such as `Content-Type`, goes with the body, and is not sent without one.|
|`HttpRequestMessage.SetText`|`(Text As String, Optional ContentType As String = "text/plain; charset=utf-8")`|The body is the text, sent as UTF-8.|
|`HttpRequestMessage.AddFormField`|`(Name As String, Value As String)`|The body is `application/x-www-form-urlencoded`: each field after those added before it, a repeated name kept.|
|`HttpClient.UrlEncode`|`(Text As String) As String`|The UTF-8 bytes of the text, percent-encoded as RFC 3986 writes a URL's parts: every byte but those of `A`-`Z`, `a`-`z`, `0`-`9`, `-`, `.`, `_` and `~` is `%XX`.|

The client sends `User-Agent: RDCore.Web/<version>` unless the code sets its own. Each request is sent over HTTP/1.1.

### Run-time error 5

|Situation|Example|
|---|---|
|A method that is not an HTTP token|`CreateRequest("GE T", url)`|
|A URL that is not an absolute `http` or `https` URL|`CreateRequest("GET", "/orders")`, `CreateRequest("GET", "ftp://example.com/")`|
|A credential the host does not have|`CreateRequest("GET", url, "Paypal")`|
|A header the client writes itself: `Authorization`, `Proxy-Authorization`, `Cookie`, `Content-Length`, `Transfer-Encoding`, and the header of the request's `Header` credential|`request.SetHeader "Authorization", "Bearer ..."`|
|A header name that is not a token, or a value with a character other than visible ASCII, a space or a tab|`request.SetHeader "X-Note", "line" & vbCrLf & "Injected: yes"`|
|Text for a request with form fields, or a field for a request with text|`request.SetText "{}"` after `AddFormField`|
|A content type given to `SetText` with a character other than visible ASCII, a space or a tab|`request.SetText "{}", "a" & vbLf`|
|A field with no name, a negative timeout, or a `Send` given anything other than a request|`request.Timeout = -1`|

---
## 10.2 Responses

`HttpClient.Send(Request As HttpRequestMessage) As HttpResponseMessage` sends the request and reads the whole response. A status is data: a `404` or a
`500` is a response, and only an exchange that fails raises an error ([§10.5](#105-errors)).

|Member|Type|Value|
|---|---|---|
|`StatusCode`|`Long`|The status code.|
|`ReasonPhrase`|`String`|The reason phrase of the status line, such as `Not Found`; an empty string when there is none.|
|`IsSuccessStatusCode`|`Boolean`|Whether the status code is from 200 to 299.|
|`Header(Name As String)`|`String`|A header's value, by its name in any case; a repeated header's values joined by `", "`; an empty string when it is absent.|
|`AllHeaders`|`String`|Every header, a `Name: value` line each, the lines separated by `vbCrLf`.|
|`ContentType`|`String`|The `Content-Type` header; an empty string when there is none.|
|`Text`|`String`|The content, decoded by its byte order mark, else by the charset of its `Content-Type`, else as UTF-8. A Windows code page such as `windows-1252` is one; a charset .NET does not support, such as `utf-7`, is read as UTF-8.|

A compressed response (`gzip`, `deflate`, `br`) is decompressed. Cookies are never kept or sent.

---
## 10.3 Redirects

`Send` follows a redirect itself, up to 5 times: the response of a sixth is the answer.

|Status|The next request|
|---|---|
|`301`, `302`, `303`|A `GET` with no body, to the `Location`.|
|`307`, `308`|The same method and body, to the `Location`.|
|Any of them, from `https` to `http`|Not made: the redirect is the answer.|

A relative `Location` is read from the URL that answered it. Each request of the chain carries the code's own headers; a credential goes only to a host it
lists ([§10.4](#104-credentials)). The execution policy decides the `Send`, not each request of the chain.

---
## 10.4 Credentials

A credential is a secret the client adds to a request that names it. It is in the host's configuration, `RDWeb:Http:Credentials:<Name>`, so the program's
code never has to handle it: the client adds it to the request it sends, after the execution policy has allowed the call.

|Key|Meaning|
|---|---|
|`Kind`|`Bearer` (the default): `Authorization: Bearer <Secret>`. `Basic`: `Authorization: Basic`, the Base64 of `<User>:<Secret>`. `Header`: `<HeaderName>: <Secret>`.|
|`Secret`|The secret, from an environment file or a secret store.|
|`Hosts`|The hosts it is sent to, by their exact names (`api.stripe.com`), each `Hosts:0`, `Hosts:1`. At least one.|
|`User`|The user of a `Basic` credential.|
|`HeaderName`|The header of a `Header` credential: any header name but `Content-Length` and `Transfer-Encoding`.|

A credential that cannot be sent stops the host before it starts: one with no secret or a secret with a character a header cannot
hold, no host, a host that is not a host name, a `Basic` one with no user, or a `Header` one with no valid header name. The message names the credential, never its secret.

```
RDWeb__Http__Credentials__Stripe__Secret=sk_live_...
RDWeb__Http__Credentials__Stripe__Hosts__0=api.stripe.com
```

|Situation|Then|
|---|---|
|A request to a host the credential lists, over `https`|The credential is added to it.|
|`CreateRequest` with a URL whose host the credential does not list, or an `http` URL|Run-time error 70, *Permission denied*. The verbose names the credential and the host.|
|A redirect to a host the credential does not list|That request is sent without it.|

Only the host's own configuration sets a credential: its `appsettings.json` files, its environment variables and its command line
([§7.2](rdweb.7.0.hosting.md#72-the-rdcoreweb-host)). The secret is never in the text of a client's error, a log line of the client or a printed
credential, which shows its name, kind and hosts.

> [!IMPORTANT]
> The site's own code can read the secret: `Program.Run` is given the whole configuration, and `Environ` reads the environment variable that holds one. The
> policy's `Environment` category, set to `Block` or `Halt` ([§7.2](rdweb.7.0.hosting.md#execution-policy)), stops `Environ` only. Run no code on the host
> that you would not trust with its secrets.

---
## 10.5 Errors

An exchange that fails raises an error of RDWeb's enumeration `HttpError`, with WinHTTP's number: code compares `Err.Number` with its member.
`Err.Source` is `RDWeb`, and `Err.Description` is the member's description, in English or in French.
The error's verbose text names the method and the URL without its user name, password or query, which can hold a key.

|Member|`Err.Number`|Raised when|
|---|---|---|
|`httpTimeout`|-2147012894 (`&H80072EE2`)|The request's `Timeout` elapsed, or the connection could not be made in 10 seconds.|
|`httpNameNotResolved`|-2147012889 (`&H80072EE7`)|The server's name could not be resolved.|
|`httpCannotConnect`|-2147012867 (`&H80072EFD`)|The connection with the server, or with its proxy, could not be made.|
|`httpConnectionDropped`|-2147012866 (`&H80072EFE`)|The connection ended before the response did, or failed in another way.|
|`httpInvalidResponse`|-2147012744 (`&H80072F78`)|The server's response is not valid HTTP.|
|`httpSecureFailure`|-2147012721 (`&H80072F8F`)|The TLS handshake failed, or the server's certificate is not trusted. The client trusts the system's certificates.|
|`httpResponseTooLarge`|-2147012712 (`&H80072F98`)|The response's content is larger than `RDWeb:Http:MaxResponseBytes` once decompressed.|

```vba
On Error Resume Next
Set response = HttpClient.Send(request)
If Err.Number = HttpError.httpTimeout Then
    ' try again later
End If
```

---
## 10.6 Host Options

The host binds the client's options from `RDWeb:Http` ([§7.2](rdweb.7.0.hosting.md#72-the-rdcoreweb-host)). Each application has one client, with one pool of
connections, each connection renewed after 2 minutes so that a server's name is resolved again. A host whose options are out of range does not start.

|Key|Default|Valid values|Meaning|
|---|---|---|---|
|`RDWeb:Http:DefaultTimeoutMs`|`10000`|`0` or more.|A request's `Timeout` until the code sets it.|
|`RDWeb:Http:MaxResponseBytes`|`16777216` (16 MB)|From `1` to `2147483647`.|The largest content a response may have, once decompressed.|
|`RDWeb:Http:Credentials:<Name>`|None.|[§10.4](#104-credentials)|The credentials a request may name.|

The proxy is the one `HTTPS_PROXY` and `HTTP_PROXY` name, when they are set.

> [!NOTE]
> A call that waits for its server holds its machine ([§6.1](rdweb.6.0.machines.md#61-the-machine-pool)): with `MaxMachines` machines, that many slow calls
> make every other request wait. A short `DefaultTimeoutMs`, and more machines than processors, keep the others served.

---
## 10.7 Execution Policy and the Run's End

`HttpClient.Send` is in the execution policy's `Network` category: what reaches a server over the network. Every other member of the library is in the
`Workspace` category, which the policy never refuses. The policy decides each `Send` before the request is made ([§7.2](rdweb.7.0.hosting.md#execution-policy)).

|`Network` rule|`HttpClient.Send`|
|---|---|
|`Allow` (the default)|Sends the request.|
|`Block`|Run-time error 70, *Permission denied*, which the program can handle. Nothing is sent.|
|`Halt`|The program stops, whatever error handler it has. Nothing is sent.|

A `Send` that waits for its server ends when the run does: at the request's deadline, when its client aborts it, or at a break. The call then raises error 18,
*User interrupt occurred*, and asks for a break, so that no error handler runs and the program stops. Once a break is acknowledged and the code goes on, the next `Send` is made as any other.

---
## Implementation

|Type or member|Role|
|---|---|
|`RDWebHttpClient`|The engine: one `HttpClient` over one `SocketsHttpHandler` for the application; it makes the requests, follows the redirects, adds the credentials and reads the responses.|
|`RDWebHttpOptions`, `RDWebHttpCredential`|The client's options and credentials, which the host binds from `RDWeb:Http`.|
|`RDWebLibraryFactory`|Makes the library's provider in each session, over the application's client, and disposes the client with it.|
|`RDWebCallProvider`|Runs the calls of `HttpClient`, `HttpRequestMessage` and `HttpResponseMessage`.|
|`RDWebHostApplication.HttpSection`|The section the host binds the options from, for each application.|

## Tests

|Rule|Test|
|---|---|
|A status is data: the response, its reason, headers and text|`RDWebHttpClientTests.AStatus_IsData_TheResponseWithItsReasonHeadersAndText`|
|The text is decoded by its byte order mark, else its charset, else as UTF-8|`RDWebHttpClientTests.AResponsesText_IsDecodedByItsByteOrderMark_ElseItsCharset_ElseAsUtf8`|
|A request is sent with its method, headers and text, as UTF-8, with the client's `User-Agent`|`RDWebHttpClientTests.ARequest_IsSentWithItsMethodHeadersAndTextBody_AsUtf8_WithTheClientsUserAgent`|
|Form fields are sent in order, percent-encoded, repeated names kept|`RDWebHttpClientTests.FormFields_AreSentPercentEncoded_InTheOrderTheyWereAdded_RepeatedNamesKept`|
|A header the client owns, or one that cannot be sent, is refused|`RDWebHttpClientTests.AHeader_TheClientOwnsOrThatCannotBeSent_IsRefused`|
|A credential is added as its kind says, to a host it lists|`RDWebHttpClientTests.ACredential_IsAddedToARequestToAHostItLists_AsItsKindSays`|
|A credential for another host or over `http` is error 70|`RDWebHttpClientTests.ACredential_ForAHostItDoesNotList_OrOverHttp_IsError70_AndAnUnknownOneError5_EachNamingNoSecret`|
|A redirect is followed as its status says|`RDWebHttpClientTests.ARedirect_IsFollowed_AsItsStatusSays_WithTheCodesHeaders`|
|A redirect carries the credential only to a host it lists|`RDWebHttpClientTests.ARedirect_CarriesTheCredential_OnlyToAHostItLists`|
|A redirect from `https` to `http` is the answer|`RDWebHttpClientTests.ARedirect_FromHttpsToHttp_IsNotFollowed_ItsResponseIsTheAnswer`|
|Redirects are followed 5 times at most|`RDWebHttpClientTests.Redirects_AreFollowedFiveTimesAtMost_TheSixthRedirectIsTheAnswer`|
|Each failed exchange is its `HttpError`|`RDWebHttpClientTests.AFailedExchange_IsItsHttpError`|
|A response over the limit is `httpResponseTooLarge`|`RDWebHttpClientTests.AResponseLargerThanTheLimit_IsHttpResponseTooLarge`|
|The request's own timeout is `httpTimeout`|`RDWebHttpClientTests.TheRequestsOwnTimeout_IsHttpTimeout`|
|A printed credential shows no secret|`RDWebHttpClientTests.ACredential_PrintsItsNameKindAndHosts_NeverItsSecret_AndSoDoTheOptions`|
|A credential that cannot be sent stops the host, naming no secret|`RDWebHostApplicationTests.ACredentialThatCannotBeSent_FailsTheHostsStart_WithoutItsSecret`|
|The options are read from their section, and each application has its own client|`RDWebHostApplicationTests.TheHttpClientsOptions_AreReadFromTheirSection_AndEachApplicationHasAClientOfItsOwn`|
|Every member of the module and its classes is answered|`RDWebCallProviderTests.ARequest_MadeAndSentThroughTheLibrary_GivesTheServersResponse_ThroughEveryMemberOfItsClasses`|
|`HttpError` is the client's, with a description in English and French|`RDWebCallProviderTests.TheHttpErrorEnumeration_IsTheClients_WithADescriptionInEachLanguage`|
|Over a loopback socket, a redirect is followed and a closed port is `httpCannotConnect`|`RDWebHttpClientIntegrationTests.OverALoopbackSocket_TheClientSendsReadsAndFollowsARedirect_AndAClosedPortIsHttpCannotConnect`|
|`Err.Source` is `RDWeb`, and `Err.Description` the member's own|`RDWebCallProviderTests.AFailedExchange_IsItsHttpErrorsNumber_AtTheCall_AndNoBreak`|
|The run's cancellation ends a `Send` as a break; after an acknowledged break the next `Send` is answered|`RDWebCallProviderTests.TheRunsCancellation_EndsASend_AsABreakAtTheCall_AndOnceTheBreakIsAcknowledgedTheNextSendIsAnswered`|
|`HttpClient.Send` is `Network`, every other member `Workspace`|`RDWebCallProviderTests.HttpClientSend_IsInTheNetworkCategory_AndEveryOtherMemberInTheWorkspace`|
|A failed call's text gives the URL without its user name, password or query|`RDWebHttpClientTests.AFailedExchangesText_GivesTheUrlWithoutItsUserInfoOrQuery`|
|In a composed program: a request is sent, and a failed exchange is an `HttpError` whose source is `RDWeb`|`RDWebHttpClientEndToEndTests.UnderAllow_AProgramSendsARequest_AndAFailedExchangeIsAnHttpErrorFromRDWeb`|
|Under `Network: Block`, `Send` is error 70, which the program handles, and nothing is sent|`RDWebHttpClientEndToEndTests.UnderBlock_Send_IsError70_WhichTheProgramHandles_AndNothingIsSent`|
|Under `Network: Halt`, `Send` stops the program whatever its handler, and nothing is sent|`RDWebHttpClientEndToEndTests.UnderHalt_Send_StopsTheProgram_WhateverItsHandler_AndNothingIsSent`|
|In a composed program, the run's end ends a `Send` that waits, as a break: no handler runs, the server's request is cancelled, the machine serves on|`RDWebHttpClientEndToEndTests.TheRunsEnd_EndsASendThatWaits_AsABreak_TheServersRequestIsCancelled_AndTheMachineServesTheNextRequest`|
