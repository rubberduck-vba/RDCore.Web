# 4.0 Binding

A request's route values, query string values and body become the procedure's arguments, each bound to the parameter of its name. The arguments pass to the
machine as JSON, and [§8.2](rdweb.8.0.json-values.md#82-from-json-to-vba) converts each one to its parameter's type. Binding is simpler than ASP.NET Core's
[model binding](https://learn.microsoft.com/aspnet/core/mvc/models/model-binding): every route and query string value is a string, and a body is the JSON it
holds.

A parameter declared `As RDWeb.RequestContext` or `As RDWeb.Configuration` is bound by none of the three: RDWeb gives it its value
([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)), and the rules of this chapter leave it out.

```vb
'@Controller("api/orders")
Option Explicit

'@HttpPost("{id}/lines")
Public Function AddLine(ByVal id As Variant, ByVal line As Variant, Optional ByVal notify As Variant) As Variant
    ' ...
End Function
```

|Request|`id`|`line`|`notify`|
|---|---|---|---|
|`POST /api/orders/7/lines?notify=yes` with `{ "item": "duck", "quantity": 3 }`|`"7"`, from the route|The body's JSON|`"yes"`, from the query string|
|`POST /api/orders/7/lines` with the same body|`"7"`|The body's JSON|No argument|

Argument names match parameters without regard to case, as VBA names do. A parameter that nothing binds gets no argument: an `Optional` parameter is
missing or takes its default value, and any other answers `400` ([§4.4](#44-values-that-do-not-convert)).

---
## 4.1 Route Values

### Syntax

The segments of the request's path that the endpoint's route parameters match ([§3.3](rdweb.3.0.routes.md#33-route-parameters)).

### Runtime Semantics

Each route value binds to the parameter its route parameter names, as a JSON string, decoded from the path: in `/api/orders/42/lines/A%20B`, `id` is
`"42"` and `line` is `"A B"`.

---
## 4.2 Query String Values

### Syntax

The request's query string: `?format=short`.

### Runtime Semantics

A query string value binds to the parameter of its name that the route does not bind, as a JSON string. A query string value that names no parameter
binds nothing.

A name given more than once depends on the type its parameter is declared as:

|Declared type|Effect of `?id=1&id=2`|
|---|---|
|`String` or `Variant`|The values bind joined by commas: `"1,2"`.|
|Any other type|`400 Bad Request` ([§4.4](#44-values-that-do-not-convert)), and the procedure does not run. An empty value counts: `?id=1&id=` gives two.|

A parameter declared with no type is a `Variant`, unless a `Def` directive or a type character gives it another type.

A route or query string value is text, so it never fills a parameter whose type is a class, `Object`, an array or a user-defined type. The host does
not start on a `GET` action that needs a value for one ([RDW00010](../diagnostics/rdw00010.md)).

---
## 4.3 Request Body

### Syntax

The body of a `POST`, `PUT`, `PATCH` or `DELETE` request, of a JSON media type: `application/json`, or a type whose suffix is `+json`.

### Static Semantics

Only an endpoint with a body parameter reads a body: the parameter `'@FromBody` names ([§2.4](rdweb.2.0.annotations.md#24-frombody)), else, for a
`POST`, a `PUT` or a `PATCH`, the first parameter its route does not bind ([§2.3](rdweb.2.0.annotations.md#23-httppost)). A `DELETE` reads a body only
with `'@FromBody`, and a `GET`, a `HEAD` or an `OPTIONS` never does.

### Runtime Semantics

|Request body|Effect|
|---|---|
|Valid JSON, of a JSON media type, that the next row does not refuse|The body's JSON binds to the body parameter, as it is: an object, an array, a string, a number, `true`, `false` or `null`. It replaces a query string value of the same name.|
|Not valid JSON, a key given twice in one object, or a key or string that is not valid Unicode text|`400 Bad Request` with a problem details body, and the procedure does not run.|
|Not of a JSON media type|`415 Unsupported Media Type` with a problem details body, and the procedure does not run.|
|No body (`Content-Length: 0`)|Nothing is read, whatever the media type. The body parameter binds as any other parameter: from a query string value of its name, or not at all.|

The whole body is read before the procedure runs. The `detail` of the problem details body is "The request body is not valid JSON." for a `400` and
"The request body of this endpoint is JSON (application/json)." for a `415`, in English or French, by the application's UI culture.

---
## 4.4 Values That Do Not Convert

### Runtime Semantics

A request answers `400 Bad Request` with a problem details body, in every environment, and the procedure does not run, when:

- a value does not convert to its parameter's type ([§8.2](rdweb.8.0.json-values.md#82-from-json-to-vba)), or a member of a body's object does not
  convert to its own;
- a parameter that is not `Optional` has no value;
- the query string gives several values to a parameter that is not a `String` or a `Variant` ([§4.2](#42-query-string-values)).

The `detail` is "The value of 'id' is missing or not valid.", in English or French by the application's UI culture, with the parameter's name as the
procedure declares it. For a body, it names the parameter, not the member. When several values are wrong, it names the first in the order the procedure
declares its parameters; a parameter the query string gives several values comes before one whose value does not convert. The body has neither the value nor
the run-time error, and nothing is logged.

The refusal of several query string values comes before the run: no service, filter, factory or `OnRequest` runs, and no kept machine is looked up or made, so the
answer is not `404` or `409` ([§6.2](rdweb.6.0.machines.md#62-kept-machines)).

These answer `500`, as a run-time error does ([§5.2](rdweb.5.0.responses.md#52-run-time-errors)):

- an error that the program's own code raises as an argument is made, such as in a `Class_Initialize` or a `Property Let`, whatever its number;
- a parameter of a type that no JSON value converts to ([§9.2](rdweb.9.0.openapi.md#92-schemas)).

A kept machine keeps its state, unless the refused request is the one that made it ([§6.2](rdweb.6.0.machines.md#62-kept-machines)).

---
## Implementation

|Type or member|Role|
|---|---|
|[`MapRDWebEndpoints`](xref:RDCore.Web.Hosting.RDWebEndpointRouteBuilderExtensions.MapRDWebEndpoints*)|Maps each endpoint; a request to it binds its arguments as this chapter describes.|
|[`RDWebEndpoint.RouteParameters`](xref:RDCore.Web.Endpoints.RDWebEndpoint.RouteParameters)|The parameters the route binds.|
|[`RDWebEndpoint.BodyParameter`](xref:RDCore.Web.Endpoints.RDWebEndpoint.BodyParameter)|The parameter the body binds.|

---
## Tests

|Rule|Test|
|---|---|
|Route values bind as strings, decoded, without regard to case|`RDWebEndpointsHostingTests.TheRouteValues_BindTheirParameters_AsStrings`|
|A query string value binds the parameter of its name; one that names none binds nothing; a parameter nothing binds gets no argument|`RDWebEndpointsHostingTests.AQueryStringValue_BindsTheParameterOfItsName_AndAParameterNothingBinds_GetsNoArgument`|
|A query string name given twice binds its values joined by commas to a `String`, a `Variant` or a parameter with no type; one value with a comma binds any type|`RDWebEndpointsHostingTests.SeveralValuesForText_AndOneValueForAnyType_ReachTheProcedure`|
|A query string name given twice answers `400` for a parameter of any other type, and runs nothing|`RDWebEndpointsHostingTests.SeveralValuesForAParameterThatHoldsOne_AnswerBadRequest_NamingIt_AndRunNothing`, and in RD-VBA `RDWebHostedControllerTests.AValueThatDoesNotFit_AnswersBadRequest_NamingItsParameter`|
|Several values that the route or the body replaces are not refused, and the first declared of several refused parameters is named|`RDWebEndpointsHostingTests.OnlyTheParametersTheQueryStringBinds_AreRefusedForSeveralValues_TheFirstDeclaredIsNamed`|
|The body binds the body parameter as the JSON it holds|`RDWebEndpointsHostingTests.APostedJsonBody_BindsTheBodyParameter_AsTheJsonItHolds`|
|The body binds the parameter `'@FromBody` names; the query string binds the others|`RDWebEndpointsHostingTests.APostedJsonBody_BindsTheParameterFromBodyNames_AndTheQueryStringStillBindsTheOthers`|
|The body replaces a query string value of the same name|`RDWebEndpointsHostingTests.APostedJsonBody_ReplacesAQueryStringValueOfTheSameName`|
|A `POST` with no body reads nothing, whatever its media type, and its body parameter binds from the query string|`RDWebEndpointsHostingTests.APostWithNoBody_ReadsNothing_AndItsBodyParameterBindsFromTheQueryString`|
|A body that is not valid JSON answers `400` and runs nothing|`RDWebEndpointsHostingTests.APostedBodyThatIsNotValidJson_AnswersBadRequest_AndRunsNothing`|
|A body with a key given twice, or text that cannot be decoded, answers `400` and runs nothing|`RDWebEndpointsHostingTests.ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing`, and in RD-VBA `RDWebHostedBodyIntegrationTests.ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing`|
|Any other JSON reaches the procedure as it was sent|`RDWebEndpointsHostingTests.ABodyThatCanBeReadWhole_ReachesTheProcedureAsItWasSent`|
|A request whose body stops arriving ends as it failed, not as a `400`|`RDWebEndpointsHostingTests.ABodyThatStopsArriving_EndsTheRequestAsItFailed_AndRunsNothing`|
|A body that is not JSON answers `415` and runs nothing|`RDWebEndpointsHostingTests.APostedBodyThatIsNotJson_AnswersUnsupportedMediaType_AndRunsNothing`|
|A refused argument answers `400`, naming its parameter, with nothing else of the error, and is not logged|`RDWebFailureResponseTests.ARefusedArgument_AnswersBadRequest_NamingItsParameter_AndNothingElseOfTheError`|
|In RD-VBA, a value that is missing or does not convert answers `400`, and an error hook is not asked|`RDWebHostedControllerTests.AValueThatDoesNotFit_AnswersBadRequest_NamingItsParameter`|
