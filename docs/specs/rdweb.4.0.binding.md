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
missing or takes its default value, and any other is error 449 ([§8.3](rdweb.8.0.json-values.md#83-arguments)).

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
binds nothing. A name given more than once binds its values joined by commas: `?tag=a&tag=b` binds `"a,b"`.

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
|A query string name given twice binds its values joined by commas|`RDWebEndpointsHostingTests.AQueryStringNameGivenTwice_BindsItsValuesJoinedByCommas`|
|The body binds the body parameter as the JSON it holds|`RDWebEndpointsHostingTests.APostedJsonBody_BindsTheBodyParameter_AsTheJsonItHolds`|
|The body binds the parameter `'@FromBody` names; the query string binds the others|`RDWebEndpointsHostingTests.APostedJsonBody_BindsTheParameterFromBodyNames_AndTheQueryStringStillBindsTheOthers`|
|The body replaces a query string value of the same name|`RDWebEndpointsHostingTests.APostedJsonBody_ReplacesAQueryStringValueOfTheSameName`|
|A `POST` with no body reads nothing, whatever its media type, and its body parameter binds from the query string|`RDWebEndpointsHostingTests.APostWithNoBody_ReadsNothing_AndItsBodyParameterBindsFromTheQueryString`|
|A body that is not valid JSON answers `400` and runs nothing|`RDWebEndpointsHostingTests.APostedBodyThatIsNotValidJson_AnswersBadRequest_AndRunsNothing`|
|A body with a key given twice, or text that cannot be decoded, answers `400` and runs nothing|`RDWebEndpointsHostingTests.ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing`, and in RD-VBA `RDWebHostedBodyIntegrationTests.ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing`|
|Any other JSON reaches the procedure as it was sent|`RDWebEndpointsHostingTests.ABodyThatCanBeReadWhole_ReachesTheProcedureAsItWasSent`|
|A request whose body stops arriving ends as it failed, not as a `400`|`RDWebEndpointsHostingTests.ABodyThatStopsArriving_EndsTheRequestAsItFailed_AndRunsNothing`|
|A body that is not JSON answers `415` and runs nothing|`RDWebEndpointsHostingTests.APostedBodyThatIsNotJson_AnswersUnsupportedMediaType_AndRunsNothing`|
