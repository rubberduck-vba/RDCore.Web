# 5.0 Responses

The machine answers each request with how the procedure ended, and RDCore.Web writes that as the response. Every outcome other than a returned value or none
answers with a problem details body (RFC 9457, media type `application/problem+json`), as ASP.NET Core writes it
([Problem details](https://learn.microsoft.com/aspnet/core/fundamentals/error-handling#problem-details)).

|Outcome|Status|Body|
|---|---|---|
|The procedure completed and returned a value|`200 OK`|The value, as JSON ([§5.1](#51-returned-values)).|
|The procedure completed and returned none|`204 No Content`|None.|
|A value of the request is missing or does not convert to its parameter's type|`400 Bad Request`|Problem details, naming the parameter ([§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert)).|
|A run-time error the procedure did not handle|`500 Internal Server Error`|Problem details, with the error's number and code in the Development environment only ([§5.2](#52-run-time-errors)), unless the program answers it.|
|No machine was idle in time, or the machine refused the request|`503 Service Unavailable`|Problem details ([§5.3](#53-other-outcomes)).|
|Any other outcome|`500 Internal Server Error`|Problem details ([§5.3](#53-other-outcomes)).|

A request to an endpoint that keeps machines answers `404`, `409` or `503` when it reaches no machine, and `204` when the procedure ends its machine with
an `End` statement ([§6.2](rdweb.6.0.machines.md#62-kept-machines)).

---
## 5.1 Returned Values

### Runtime Semantics

A `Function` or a `Property Get` that completes answers `200 OK`, with the value it returned as the JSON body (media type `application/json`).
[§8.1](rdweb.8.0.json-values.md#81-from-vba-to-json) converts the value. `Empty`, `Null` and `Nothing` are the body `null`.

A `Sub` that completes answers `204 No Content`, with no body.

---
## 5.2 Run-time Errors

### Runtime Semantics

A run-time error that the procedure does not handle answers `500 Internal Server Error` with a problem details body. A value of the request that its
parameter does not take is not one: it answers `400` ([§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert)). What the body of a `500` says depends
on the application's [environment](https://learn.microsoft.com/aspnet/core/fundamentals/environments). In the Development environment, RDCore.Web sets
these members, and ASP.NET Core adds its own, such as `type`.

|Member|Value|
|---|---|
|`status`|`500`.|
|`title`|`Run-time error 'n'`, where `n` is the error's number, in English or French by the application's UI culture.|
|`detail`|The error's description, as `Err.Description` gives it.|
|`errorNumber`|The error's number, as `Err.Number` gives it.|
|`errorCode`|The error's diagnostic code, such as `VBR00011`: `VBR` for one the runtime raised, `VBA` for one the program raised ([**RD-VBAL §2.6.3** Runtime Errors](https://rubberduck-vba.github.io/RDCore/specs/rd-vbal.2.6.3.runtime-errors.html)).|

In any other environment, RDCore.Web neither sends nor logs an error's description, since it can hold data: the body has only the `type`, `title` and `status`
that ASP.NET Core gives a `500`. It has no `detail`, `errorNumber`, `errorCode`, module or procedure name, so a client of a live site must not count on
`errorNumber`. To read an error's description, make the request again on your own machine, with the application in the Development environment.

A program can answer these errors itself: a controller with `IErrorHook`, and one function for every controller, the
[exception handler](rdweb.7.0.hosting.md#errors-of-every-controller). The `500` above is the answer when neither returns a result.

> [!IMPORTANT]
> In the Development environment the `500` holds the error's description. A site that visitors reach runs in another environment. An exception handler
> that sends the description back sends it in every environment.

An error in `Program.Run` is not a request's: it stops the host's start ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)), and the startup error
gives its description in every environment. The site's owner reads it, and no visitor gets it.

### The log

Each `500` that RDCore.Web answers of its own, for a run-time error or another outcome ([§5.3](#53-other-outcomes)), is logged in every environment as
one line of level `Error` in the category `RDCore.Web.Requests`:

```
OrdersController.Ratio answered 500: RuntimeError, error 11.
```

|Value|Content|
|---|---|
|`Module`, `Procedure`|The endpoint's module and procedure, whichever procedure raised the error.|
|`Outcome`|How the run ended.|
|`Number`|The run-time error's number, or `0` for another outcome.|

The line has no description, path or argument. A run that a visitor interrupted by leaving is not logged, and neither is a `503` or a status the
program chose ([§5.4](#54-results)).

For a run-time error that the [exception handler](rdweb.7.0.hosting.md#errors-of-every-controller) is asked about, this line takes the place of the one
above, whatever the request answers. When the visitor leaves while the exception handler runs, the line is the one above.

|The exception handler|Level|Line|
|---|---|---|
|Returned a result|`Warning`|`OrdersController.Ratio: run-time error 11 (VBR00011), answered 503 by Errors.AnswerTo.`|
|Returned `Nothing`|`Error`|`OrdersController.Ratio: run-time error 11 (VBR00011), not answered by Errors.AnswerTo.`|
|Did not complete|`Error`|`OrdersController.Ratio: run-time error 11 (VBR00011); Errors.AnswerTo did not complete: RuntimeError, error 5.`|
|Its run threw an exception|`Error`|`OrdersController.Ratio: run-time error 11 (VBR00011); Errors.AnswerTo did not complete: System.InvalidOperationException.`|

These lines have no description, path, header or claim either, and no message of an exception.

Outside the Development environment, an exception thrown while a request is run or answered is a plain `500` too, with its own line of level `Error` in
the same category:

```
OrdersController.Ratio answered 500: System.InvalidOperationException.
   at ...
```

|Value|Content|
|---|---|
|`Module`, `Procedure`|The endpoint's module and procedure.|
|`Exception`|The exception's type.|
|`Stack`|The exception's stack, then the type and stack of each exception inside it.|

The line has no message of any exception, and the logger is not given the exception. The application's own exception handler does not see it. A response
that has already started keeps the status it sent: the line is logged, and the server ends the connection. In the Development environment, the
exception goes on to ASP.NET Core, which shows and logs it whole: make the request again there to read the message. A `BadHttpRequestException`, and
what a visitor's leaving causes, stay ASP.NET Core's in every environment.

---
## 5.3 Other Outcomes

### Runtime Semantics

The `title` and `detail` of a `500` below are those of the Development environment. In any other environment, a `500` is the plain one of
[§5.2](#52-run-time-errors).

|Outcome|Status|`title`|
|---|---|---|
|No machine was idle in time ([§6.1](rdweb.6.0.machines.md#deadlines)), or the machine refused the request|`503 Service Unavailable`|`The machine refused the request.`|
|The procedure was not found|`500 Internal Server Error`|`There is no procedure Module.Procedure to invoke.`|
|Any other: the program had a syntax error, halted at an `End` statement on a machine of the pool, was interrupted, or ran code that is not implemented|`500 Internal Server Error`|`The procedure Module.Procedure did not complete (Outcome).`|

The `title` of a `500` or a `503` is in English or French by the application's UI culture, and the `detail` is the machine's explanation of the
outcome. A `401` or a `403` of `'@Authorize` ([§2.9](rdweb.2.0.annotations.md#29-authorize-and-allowanonymous)) is ASP.NET Core's own, and has no body.

A `503` has the header `Retry-After: 1`: the client may send the request again a second later.

---
## 5.4 Results

### Runtime Semantics

An action answers with the `Result` it returns: a `Function` declared `As RDWeb.Result` returns one of the standard module `RDWeb.Results`. Such
an action has the program served with the RDWeb library's dispatch ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)), which answers it.

|Function|Status|Body|
|---|---|---|
|`Ok(value)`|`200 OK`|The value, as JSON, or none.|
|`Created(location, value)`|`201 Created`, with the `Location` header|The value, as JSON, or none.|
|`NoContent`|`204 No Content`|None.|
|`BadRequest(detail)`|`400 Bad Request`|Problem details, with the `detail`.|
|`Forbid`|`403 Forbidden`|Problem details.|
|`NotFound`|`404 Not Found`|Problem details.|
|`Redirect(url)`|`302 Found`, with the `Location` header|None.|
|`Status(code, message)`|The code, from 100 to 599|For a `4xx` or a `5xx`, problem details with the message as the `detail`. For any other code, the message as a JSON string, or none.|

`Status` raises error 5 for a code below 100 or above 599, which answers `500` ([§5.2](#52-run-time-errors)), and
[RDW00007](../diagnostics/rdw00007.md) reports a literal one. The problem details of a result have the `status` and the `detail`, and ASP.NET Core adds
its own members, such as `title` and `type`.

In the `Location` header, each character that is not ASCII, control characters apart, is written as its UTF-8 bytes, percent-encoded
([RFC 3987 §3.1](https://www.rfc-editor.org/rfc/rfc3987#section-3.1)): `/réservations` is sent as `/r%C3%A9servations`. The rest of the address is sent
as written. A line break or a C1 control character in it is refused with a `500`.

```vb
'@HttpGet("{id}/state")
Public Function State(ByVal id As Long) As RDWeb.Result
    If id = 7 Then
        Set State = RDWeb.Results.Status(404, "No order 7.")
    Else
        Set State = RDWeb.Results.Status(202, "Order " & CStr(id) & " is queued.")
    End If
End Function
```

---
## Implementation

|Type or member|Role|
|---|---|
|[`MapRDWebEndpoints`](xref:RDCore.Web.Hosting.RDWebEndpointRouteBuilderExtensions.MapRDWebEndpoints*)|Maps each endpoint; a request to it answers as this chapter describes.|
|[`ExecutionOutcome`](xref:RDCore.SDK.Platform.Protocol.ExecutionOutcome)|How the procedure ended, which picks the response.|
|`RDWebLibraryFactory`|Makes the provider that runs the calls of the `RDWeb` library, `RDWeb.Results` among them, in a runtime session.|

---
## Tests

|Rule|Test|
|---|---|
|A value is the JSON body of a `200`|`RDWebEndpointsHostingTests.TheValueAProcedureReturns_IsTheJsonBodyOfTheResponse`|
|A value of `null` is the body `null`|`RDWebEndpointsHostingTests.AProcedureThatReturnsNull_AnswersJsonNull`|
|No value answers `204`|`RDWebEndpointsHostingTests.AProcedureThatReturnsNoValue_AnswersNoContent`|
|In Development, a run-time error answers `500` with its number, code and description|`RDWebEndpointsHostingTests.ARunTimeError_AnswersInternalServerError_WithTheErrorsNumberAndCode`|
|In any other environment, a `500` has no detail, number, code or name|`RDWebFailureResponseTests.OutsideDevelopment_ARunTimeError_AnswersAPlainInternalServerError`, `RDWebFailureResponseTests.OutsideDevelopment_ARunThatDoesNotComplete_AnswersAPlainInternalServerError_AndIsLogged`, `RDWebFailureResponseTests.OutsideDevelopment_AResponseThatCannotBeRead_AnswersAPlainInternalServerError_AndIsLogged`, `RDWebFailureResponseTests.ARealProgramsUnhandledError_IsDescribedInDevelopmentOnly_AndByNoLogLine`|
|A `500` for a run-time error is logged once, with its number and place only|`RDWebFailureResponseTests.ARunTimeError_IsLoggedOnce_WithItsNumberAndPlace_AndNothingElseOfIt`|
|A `503`, a status the program chose and a run a visitor interrupted are not logged|`RDWebFailureResponseTests.OutsideDevelopment_ARefusedRequest_SaysWhy_AndIsNotLogged`, `RDWebFailureResponseTests.OutsideDevelopment_AStatusTheProgramChose_AnswersWithItsDetail_AndIsNotLogged`, `RDWebFailureResponseTests.ARunOfAVisitorWhoLeft_IsLogged_UnlessTheirLeavingInterruptedIt`|
|Outside Development, an exception is a plain `500`|`RDWebFailureResponseTests.OutsideDevelopment_AnException_AnswersAPlainInternalServerError`, `RDWebFailureResponseTests.OutsideDevelopment_AResponseThatThrowsAsItIsWritten_AnswersAPlainInternalServerError_AndIsLogged`|
|Its line has the types and stacks, and no line has a message|`RDWebFailureResponseTests.AnException_IsLoggedOnce_WithItsPlaceTypesAndStack_AndNoMessageByAnyLine`, `RDWebFailureResponseTests.AnAggregateException_IsLoggedWithTheTypeOfEachExceptionInIt_AndNoMessage`|
|An exception that is ASP.NET Core's goes on to it|`RDWebFailureResponseTests.AnExceptionOfAspNetCores_GoesOn_AndIsNotLogged`, `RDWebFailureResponseTests.AnExceptionOfAVisitorWhoLeft_IsRDWebs_UnlessTheirLeavingCausesIt`|
|A refused request answers `503`, with when to retry|`RDWebEndpointsHostingTests.ARefusedRequest_AnswersServiceUnavailable_WithWhenToRetry`|
|A procedure not found, halted, or not implemented answers `500` with problem details|`RDWebEndpointsHostingTests.AProcedureThatDoesNotComplete_AnswersInternalServerError`|
|A `4xx` or `5xx` status an action returns is its status, with its message as the problem details' `detail`|`RDWebHostedControllerTests.AnErrorStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheProblemDetailsDetail`|
|Any other status an action returns is its status, with its message as the body|`RDWebHostedControllerTests.AnyOtherStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheBody`|
|A result is answered with its status in a program with nothing else the dispatch needs|`RDWebPlainControllerTests.AnErrorStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheProblemDetailsDetail`, `RDWebPlainControllerTests.AnyOtherStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheBody`|
|Each function of `RDWeb.Results` makes a result of its status, with its location, detail and body|`RDWebCallProviderTests.EachResult_HasItsStatus_AndNoLocationDetailOrBody_WhenGivenNone`, `RDWebCallProviderTests.ACreated_HasItsLocationAndBody_ARedirectItsLocation_AndABadRequestItsDetail`, `RDWebCallProviderTests.AStatus_HasItsCode_ItsMessageTheDetailOfAnErrorAndTheBodyOfAnyOther`|
|A `Location` is sent in ASCII, its other characters percent-encoded as UTF-8|`RDWebHostDispatchTests.WhatResponseOfReturns_IsTheResponse`|
|A line break or a C1 control character in a `Location` is refused|`RDWebHostDispatchTests.AControlCharacterInALocation_IsRefused_AndAddsNoHeader`|
|`Status` raises error 5 for a code outside 100 to 599|`RDWebCallProviderTests.AStatusOutsideTheHttpCodes_IsError5`|
|`Created` with no location, and `Redirect` with no URL, raise error 5|`RDWebCallProviderTests.ACreatedWithNoLocation_OrARedirectWithNoUrl_IsError5`|
|A literal code outside 100 to 599 is `RDW00007`|`StatusCodeOutOfRangeTests.ACodeThatIsNotAnHttpStatusCode_IsReportedAsAnError_AtTheCode`|
