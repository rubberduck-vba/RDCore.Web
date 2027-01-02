# 2.0 Annotations

An RDCore.Web application declares its endpoints with comment annotations. `'@Controller` makes a module a controller; `'@HttpGet`, `'@HttpPost` and
the annotations of the other HTTP methods make a procedure of a controller an endpoint, and `'@FromBody` names the parameter a request's body binds
to. `'@KeptMachine` keeps a machine for each key of a controller, and `'@NewMachine` makes it. `'@Service` declares a service,
`'@ControllerFactory` names the function that makes a controller, and `'@Authorize` and `'@AllowAnonymous` say who may reach it. They follow the
comment annotation syntax of
[**RD-VBAL §3.0.1.1** Comment Annotations Syntax](https://rubberduck-vba.github.io/RDCore/specs/rd-vbal.3.0.1.token-semantics.html#3011-comment-annotations-syntax):
to VBA they are comments, so an annotated module compiles as it is.

[`RDWebEndpointReader`](xref:RDCore.Web.Endpoints.RDWebEndpointReader) reads a module's endpoints from the annotations of its parse, or those of every
module of a program.

The RDWeb extension declares these annotations in its manifest, with a description of each one and of its argument in English and French: the platform
knows them, and where each one is legal, without starting the extension.

An argument is a string literal or a name, and the two are the same: `'@HttpGet orders` is `'@HttpGet("orders")`. A route with a `/`, a `{` or a `-` is not a
name, and takes quotation marks: `'@Controller "api/orders"`. An argument past an annotation's last parameter is ignored: `'@HttpGet("orders", "more")` is
`'@HttpGet("orders")`. A comment after an annotation starts with a colon: `'@AllowAnonymous : temporary`. The host refuses to start on an annotation whose
required argument is left out, or is written as a number or an expression, and on one that other text follows without the colon
([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)).

Nothing reads an annotation written in such text: `'@Description "The orders" needs @Authorize "Admins"` would leave an endpoint open. In a module that
serves an endpoint, the host refuses to start when the text names one of the annotations below, on any line of the module and after any annotation,
another extension's included. In a file of blocks, each block is a module of its own. In a class that serves none, only the text
after its `'@Service` is checked. Write `'@Authorize "Admins"` on a comment line of its own, in the module's declarations section with a blank line under it,
or directly above the procedure. A colon is for a comment only: it makes a comment of the whole rest of the line, and an annotation there has no effect.

|Annotation|Kind|Written|Argument|
|---|---|---|---|
|`'@Controller`|Module annotation|In the module's declarations section, or above the header of a block (`Module Name`, `Class Name`) in a file of blocks.|The controller's route ([§3.1](rdweb.3.0.routes.md#31-controller-routes)). Optional.|
|`'@HttpGet`|Member annotation|Immediately above the procedure.|The endpoint's route ([§3.2](rdweb.3.0.routes.md#32-endpoint-routes)). Optional.|
|`'@HttpPost`|Member annotation|Immediately above the procedure.|The endpoint's route. Optional.|
|`'@HttpPut`, `'@HttpPatch`, `'@HttpDelete`, `'@HttpHead`, `'@HttpOptions`|Member annotation|Immediately above the procedure.|The endpoint's route. Optional ([§2.3](#other-http-methods)).|
|`'@FromBody`|Member annotation|Immediately above the procedure, with its HTTP method annotations.|The body parameter's name ([§2.4](#24-frombody)).|
|`'@KeptMachine`|Module annotation|With `'@Controller`.|The route parameter whose value is the machine's key ([§2.5](#25-keptmachine)).|
|`'@NewMachine`|Member annotation|Immediately above the procedure, with its HTTP method annotations.|None ([§2.6](#26-newmachine)).|
|`'@Service`|Module annotation|In the declarations section of a class module.|The service's name, then its lifetime. Both optional ([§2.7](#27-service)).|
|`'@ControllerFactory`|Module annotation|In the declarations section of a controller class module with a default instance.|The factory's name ([§2.8](#28-controllerfactory)).|
|`'@Authorize`|Module or member annotation|With `'@Controller`, above the header of a block or with a blank line under them, or immediately above the procedure.|A policy's name. Optional ([§2.9](#29-authorize-and-allowanonymous)).|
|`'@AllowAnonymous`|Module or member annotation|With `'@Controller`, above the header of a block or with a blank line under them, or immediately above the procedure.|None ([§2.9](#29-authorize-and-allowanonymous)).|

Annotation names are compared without regard to case, as RD-VBA names are: `'@httpget` is `'@HttpGet`. A `'@Controller` below the first procedure of a
module is not in its declarations section, and does not make it a controller.

Only a `Public` `Sub` or `Function` serves an endpoint, or one with no access modifier, which is `Public`. A `Private` or `Friend` procedure serves none.

```vb
'@Controller("api/orders")
Option Explicit

'@HttpGet("{id}")
Public Function Order(ByVal id As Variant) As Variant
    ' ...
End Function

'@HttpPost
Public Sub Add(ByVal order As Variant)
    ' ...
End Sub
```

`Order` serves `GET /api/orders/{id}`, and `Add` serves `POST /api/orders`.

---
## 2.1 `'@Controller`

### Syntax

```vb
'@Controller
'@Controller("route")
```

The argument is a string literal: the route that prefixes the routes of the module's endpoints.

### Static Semantics

|Case|Controller route|
|---|---|
|`'@Controller("api/orders")`|`api/orders`.|
|`'@Controller` with no argument|The conventional route: the module's name less a `Controller` suffix ([§3.1](rdweb.3.0.routes.md#31-controller-routes)).|

A class module with a default instance (`Attribute VB_PredeclaredId = True`,
[**MS-VBAL §5.2.4.1.2** Default Instance Variables Static Semantics](https://learn.microsoft.com/openspecs/microsoft_general_purpose_programming_languages/ms-vbal/189fb41b-cc3a-4999-a6d2-ba89f72d2870))
is a controller as any class module is. Its default instance runs only its factory, `Create` or the public `Function` that `'@ControllerFactory` names
([§2.8](#28-controllerfactory)), and each request's procedure runs on the object the factory returns ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)).
A controller is a standard module or a class module, with a default instance or without.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.Controller`](xref:RDCore.Web.Endpoints.RDWebAnnotations.Controller)|The annotation's name.|
|[`RDWebEndpointReader.Read`](xref:RDCore.Web.Endpoints.RDWebEndpointReader.Read*)|Reads the endpoints of a controller module, with a default instance or without.|
|[`RDWebEndpoint.FromAnnotation`](xref:RDCore.Web.Endpoints.RDWebEndpoint.FromAnnotation*)|Takes the argument as `controllerRoute`; `null` when the annotation writes none.|

---
## 2.2 `'@HttpGet`

### Syntax

```vb
'@HttpGet
'@HttpGet("route")
```

The argument is a string literal: the endpoint's route, under the controller's.

### Static Semantics

The annotation declares an endpoint for the HTTP `GET` method, served by the procedure immediately below it. Its route is made as
[§3.2](rdweb.3.0.routes.md#32-endpoint-routes) describes. A `GET` endpoint has no body parameter: the route and the query string bind every parameter
that RDWeb does not give by its type ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)).

The value of an address is text. A parameter of a `GET` endpoint that RDWeb does not give, and whose type is a class, `Object`, an array or a
user-defined type, is [RDW00010](../diagnostics/rdw00010.md): an error in the editor, and the host does not start. A `ParamArray`, and an `Optional`
parameter that no route names, are allowed.

### Runtime Semantics

A `GET` request whose path matches the endpoint's route runs the procedure. A request of another method on that route answers `405 Method Not Allowed`
and runs nothing.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.HttpGet`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpGet)|The annotation's name.|
|[`RDWebAnnotations.HttpMethodOf`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpMethodOf*)|`GET` for `HttpGet`, without regard to case.|
|`RDWebHostApplication.CreateAsync`|Refuses the start on a parameter that no address can give a value to.|
|[`ClassParameterOfGetAnalyzer`](xref:RDCore.Web.Diagnostics.ClassParameterOfGetAnalyzer)|Reports such a parameter in the editor.|

---
## 2.3 `'@HttpPost`

### Syntax

```vb
'@HttpPost
'@HttpPost("route")
```

The argument is a string literal: the endpoint's route, under the controller's.

### Static Semantics

The annotation declares an endpoint for the HTTP `POST` method, served by the procedure immediately below it. Its route is made as
[§3.2](rdweb.3.0.routes.md#32-endpoint-routes) describes. The body parameter, which the request's JSON body binds to, is the one `'@FromBody` names
([§2.4](#24-frombody)), else the first parameter of the procedure that the route does not bind. A `POST` whose route binds every parameter, and that has
no `'@FromBody`, has no body parameter.

### Runtime Semantics

A `POST` request whose path matches the endpoint's route runs the procedure. A request of another method on that route answers
`405 Method Not Allowed` and runs nothing.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.HttpPost`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpPost)|The annotation's name.|
|[`RDWebAnnotations.HttpMethodOf`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpMethodOf*)|`POST` for `HttpPost`, without regard to case.|
|[`RDWebEndpoint.BodyParameter`](xref:RDCore.Web.Endpoints.RDWebEndpoint.BodyParameter)|The parameter the body binds to.|

### Other HTTP Methods

```vb
'@HttpPut("{id}")
'@HttpPatch("{id}")
'@HttpDelete("{id}")
'@HttpHead("{id}")
'@HttpOptions
```

Each annotation declares an endpoint for its HTTP method, as `'@HttpPost` does for `POST`: its argument is the optional route, a procedure may have
several, and a request of another method on the route answers `405 Method Not Allowed`. They differ in the body they bind.

|Annotation|Method|Body parameter|
|---|---|---|
|`'@HttpPut`|`PUT`|As a `POST`'s: the one `'@FromBody` names, else the first parameter the route does not bind.|
|`'@HttpPatch`|`PATCH`|As a `POST`'s.|
|`'@HttpDelete`|`DELETE`|The one `'@FromBody` names; none without it.|
|`'@HttpHead`|`HEAD`|None. The response has the status and headers of the procedure's, and no body.|
|`'@HttpOptions`|`OPTIONS`|None.|

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.HttpPut`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpPut), [`HttpPatch`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpPatch), [`HttpDelete`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpDelete), [`HttpHead`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpHead), [`HttpOptions`](xref:RDCore.Web.Endpoints.RDWebAnnotations.HttpOptions)|The annotations' names.|
|[`RDWebAnnotations.BindsBody`](xref:RDCore.Web.Endpoints.RDWebAnnotations.BindsBody*)|Whether a method binds a body: `POST`, `PUT`, `PATCH` and `DELETE`.|
|[`RDWebAnnotations.BindsBodyImplicitly`](xref:RDCore.Web.Endpoints.RDWebAnnotations.BindsBodyImplicitly*)|Whether it binds one without `'@FromBody`: `POST`, `PUT` and `PATCH`.|

---
## 2.4 `'@FromBody`

### Syntax

```vb
'@HttpPost("{id}/lines")
'@FromBody("line")
Public Function AddLine(ByVal id As Variant, ByVal notify As Variant, ByVal line As Variant) As Variant
    ' ...
End Function
```

The argument is a string literal: the name of a parameter of the procedure. The annotation names a parameter because a parameter list holds no comment.

### Static Semantics

A parameter that RDWeb gives by its type ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)) is bound by neither the body nor the query string, and the
rules below leave it out.

|Case|Effect|
|---|---|
|A `POST`, `PUT`, `PATCH` or `DELETE` endpoint|The body binds to the parameter named, matched without regard to case and written as the procedure spells it. The other parameters the route does not bind are bound from the query string.|
|A `GET`, `HEAD` or `OPTIONS` endpoint|None: it binds no body, whatever `'@FromBody` names.|
|A name that is not a parameter of the procedure, or is that of one RDWeb gives by its type|An error: `FromAnnotation` throws `RDWebEndpointException`, whose message names the parameter, the module and the procedure.|
|A name that is a parameter the route binds|The same error.|

A `POST`, a `PUT` or a `PATCH` with no `'@FromBody` still binds its body, to the first parameter the route does not bind; a `DELETE` binds none. Diagnostic
[RDW00001](../diagnostics/rdw00001.md) reports it, with a quick fix that adds the annotation, and [RDW00002](../diagnostics/rdw00002.md) reports each
further parameter that neither the route nor the body binds.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.FromBody`](xref:RDCore.Web.Endpoints.RDWebAnnotations.FromBody)|The annotation's name.|
|[`RDWebEndpoint.FromAnnotation`](xref:RDCore.Web.Endpoints.RDWebEndpoint.FromAnnotation*)|Takes the argument as `bodyParameter`; `null` when the procedure has none.|

---
## 2.5 `'@KeptMachine`

### Syntax

```vb
'@Controller("api/games/{game}")
'@KeptMachine("game")
Option Explicit
```

The argument is the name of a parameter of the controller's routes, written as a string literal or as a name: `'@KeptMachine game`. Left out, written as
a number or an expression, or followed by text with no colon, it is
[RDW00008](../diagnostics/rdw00008.md), and the host does not start on a controller that has it.

### Static Semantics

|Case|Effect|
|---|---|
|Every endpoint of the controller|Keyed by the value of the route parameter named. A request runs on its key's machine ([§6.2](rdweb.6.0.machines.md#62-kept-machines)).|
|The procedure has a parameter of that name|The route value binds to it, as any route value does.|
|The procedure has none|The route value binds nothing: the key need not be a parameter of the procedure.|
|An endpoint whose route has no parameter of that name|An error: `FromAnnotation` throws `RDWebEndpointException`, whose message names the key, the module and the procedure.|

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.KeptMachine`](xref:RDCore.Web.Endpoints.RDWebAnnotations.KeptMachine)|The annotation's name.|
|[`RDWebEndpoint.KeptMachineKey`](xref:RDCore.Web.Endpoints.RDWebEndpoint.KeptMachineKey)|The route parameter named; `null` for an endpoint whose requests run on a machine of the pool.|

---
## 2.6 `'@NewMachine`

### Syntax

```vb
'@HttpPost("new")
'@NewMachine
Public Sub NewGame()
    ' ...
End Sub
```

The annotation takes no argument.

### Static Semantics

A request to the endpoint makes its key's machine, then runs the procedure on it. A request to any other endpoint of the controller runs on the machine its
key has. A `'@NewMachine` in a controller without `'@KeptMachine` is an error: `FromAnnotation` throws `RDWebEndpointException`.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.NewMachine`](xref:RDCore.Web.Endpoints.RDWebAnnotations.NewMachine)|The annotation's name.|
|[`RDWebEndpoint.MakesMachine`](xref:RDCore.Web.Endpoints.RDWebEndpoint.MakesMachine)|Whether a request makes its key's machine.|

---
## 2.7 `'@Service`

### Syntax

```vb
'@Service
'@Service("IOrderRepository")
'@Service("IClock", "Singleton")
```

The arguments are string literals: the service's name, then its lifetime.

### Static Semantics

A class module with `'@Service` is a service: a parameter of a factory, a filter or another service whose declared type is the service's name is given
an object of the class ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)).

|Argument|Meaning|
|---|---|
|Name|The type a parameter declares to be given the service. The class is that type, or names it in an `Implements` statement ([**MS-VBAL §5.2.4.2** Implements Directive](https://learn.microsoft.com/openspecs/microsoft_general_purpose_programming_languages/ms-vbal/da526020-9b41-44a6-a5f3-47a7ac255a9e)). Without it, the class's own name.|
|Lifetime|`Scoped` (one object per request), `Transient` (one for each parameter that needs it) or `Singleton` (one per machine), in any case. Without it, `Scoped`.|

The object is a `New` one, or, for a class with a default instance, the one its `Create` function returns, run on the default instance. `Create` can take
other services, the request's context and the host's configuration. Names are compared without regard to case (**MS-VBAL §3.3.5** Identifier Tokens).
`Read` throws `RDWebServiceException` for a `'@Service` that is not in a class module, a lifetime that is none of these, or a class that is not the type
its name is and does not implement it. Two classes that declare one name are [RDW00005](../diagnostics/rdw00005.md). A registration that `Program.Run`
makes of the same name wins over the class ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)).

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.Service`](xref:RDCore.Web.Endpoints.RDWebAnnotations.Service)|The annotation's name.|
|[`RDWebServiceReader`](xref:RDCore.Web.Services.RDWebServiceReader)|Reads the service a class declares, and the services of a program, each name once.|
|[`RDWebService`](xref:RDCore.Web.Services.RDWebService)|A service: its name, its lifetime and its class.|

---
## 2.8 `'@ControllerFactory`

### Syntax

```vb
'@Controller("api/orders")
'@ControllerFactory("Create")
Option Explicit
```

The argument is a string literal: the name of a public `Function` of the class.

### Static Semantics

The factory of a controller class with a default instance makes the object that runs each request's procedure. It runs on the default instance, and each
of its parameters is given a service ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)). Without `'@ControllerFactory`, the factory is the class's
`Create` function. A factory that the class does not have is a startup error. A factory parameter that is not of an object type is
[RDW00006](../diagnostics/rdw00006.md). The annotation does nothing on a class without a default instance, whose object is a `New` one.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.ControllerFactory`](xref:RDCore.Web.Endpoints.RDWebAnnotations.ControllerFactory)|The annotation's name.|
|[`RDWebServiceReader.DefaultFactory`](xref:RDCore.Web.Services.RDWebServiceReader.DefaultFactory)|`Create`: the factory when no annotation names another.|

---
## 2.9 `'@Authorize` and `'@AllowAnonymous`

### Syntax

```vb
'@Authorize
'@Authorize("Admins")
'@AllowAnonymous
```

`'@Authorize` takes an optional argument, the name of a policy that `Program.Run` adds: `'@Authorize Admins` is `'@Authorize("Admins")`. `'@AllowAnonymous` takes no argument.

### Static Semantics

`'@Authorize` is ASP.NET Core's [`[Authorize]`](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/simple), with the policy it names,
and `'@AllowAnonymous` is `[AllowAnonymous]`: ASP.NET Core's authorization answers for both.

Directly above the module's first procedure, with no blank line between, an `'@Authorize` or an `'@AllowAnonymous` is that procedure's alone, even when
it is written with `'@Controller`: the controller's other endpoints do not have it. An `'@Authorize` written there with `'@Controller` reads as the
controller's, so it is illegal when the procedure serves an endpoint. For the whole controller, leave a blank line under the annotations:

```vb
'@Controller "api/orders"
'@Authorize "Admins"

'@HttpGet
Public Function List() As String
```

Above the header of a controller's block, it is the whole controller's, with no blank line under it.

|Case|Effect|
|---|---|
|`'@Authorize` with no policy|A signed-in user: of the default scheme ([§7.4](rdweb.7.0.hosting.md#74-authentication)), or of the schemes the endpoint's other policies name.|
|`'@Authorize` on the controller and on the action|The request meets each.|
|Policies of two schemes on one endpoint|The schemes add up: a token of either is tried against every policy, as in ASP.NET Core.|
|`'@AllowAnonymous` on the action|Any request reaches the action, even when the controller has `'@Authorize`.|
|`'@AllowAnonymous` on the controller|Any request reaches each action. An `'@Authorize` of the controller or of an action is illegal.|
|An endpoint mapped without the host, by `MapRDWebEndpoints`|The schemes and the policies are those of the application it is mapped into. In an application without `UseAuthorization`, a request to an endpoint with `'@Authorize` fails and runs nothing.|

In a module that serves an endpoint, an `'@Authorize` that is malformed or misleading, or that protects no endpoint, is
[RDW00009](../diagnostics/rdw00009.md), an error, and the host does not start:

|Case|Example|
|---|---|
|An argument after a policy left out or blank|`'@Authorize , "Admins"`|
|A type character or brackets in the name|`'@Authorize$`, `'@[Authorize]`|
|Attached to nothing|`'@Authorize` below the first procedure, with a blank line under it|
|Attached to a declaration that serves no endpoint: a `Declare`, an `Event`, a `Property`, a `Private` or `Friend` procedure, or a public one with no HTTP method annotation|`'@Authorize`, then `Private Sub Class_Initialize()`|
|On the header line of a block that serves an endpoint|`Module Orders '@Authorize`|
|Outside the blocks of a file, when a block serves an endpoint and the file's own module serves none|`'@Authorize`, a blank line, then `Module Orders`|
|Written with `'@Controller` directly above an action|`'@Controller`, `'@Authorize`, `'@HttpGet`, then the action|
|Under a controller's `'@AllowAnonymous`, on the controller or an action|`'@Controller`, `'@AllowAnonymous` and a blank line, then `'@Authorize` above an action|
|Named in the text after another annotation|`'@Description "The orders" needs @Authorize`|

In a file whose own module is a controller too, an `'@Authorize` in that module's declarations section is legal, and does not protect the endpoints of the
block below it. An annotation of any other name, such as `'@Authorise`, is unknown: the host starts, and the endpoint has no `'@Authorize`.

On a controller with `'@KeptMachine` ([§2.5](#25-keptmachine)), authorization decides who may call the controller. It does not decide whose kept
program a caller reaches: any signed-in user who meets the policies and knows or guesses another visitor's key reaches that program.

### Runtime Semantics

Where an endpoint requires a user, a request with no valid token answers `401 Unauthorized`, with the scheme's `WWW-Authenticate` header, and one whose
user does not meet a policy answers `403 Forbidden`. Neither response has a body, and nothing runs for either.

On a controller with `'@KeptMachine`, as on any other, `Context.User` (`Context` being the action's `RequestContext` parameter) is the user of the
request being run, with or without `'@Authorize` ([§7.3](rdweb.7.0.hosting.md#73-the-request-dispatch)). The context is that request's and goes when it
ends. What the program's code stores of a user stays for the next caller of that key.

### Implementation

|Type or member|Role|
|---|---|
|[`RDWebAnnotations.Authorize`](xref:RDCore.Web.Endpoints.RDWebAnnotations.Authorize)|The annotation's name.|
|[`RDWebAnnotations.AllowAnonymous`](xref:RDCore.Web.Endpoints.RDWebAnnotations.AllowAnonymous)|The annotation's name.|
|[`IllegalAuthorizeAnalyzer`](xref:RDCore.Web.Diagnostics.IllegalAuthorizeAnalyzer)|Reports each illegal `'@Authorize` of a module in the editor.|
|[`IllegalAuthorizeInFileOfBlocksAnalyzer`](xref:RDCore.Web.Diagnostics.IllegalAuthorizeInFileOfBlocksAnalyzer)|Reports, in the editor, each one written outside a file's blocks that is illegal because a block serves an endpoint.|
|[`RDWebEndpointReader.Read`](xref:RDCore.Web.Endpoints.RDWebEndpointReader.Read*)|Refuses the program on the first one.|

---
## Other annotations

An annotation of any other name declares no endpoint: `FromAnnotation` returns `null` for it, and a procedure with only such annotations is not served.

---
## Implementation

|Type or member|Role|
|---|---|
|[`RDWebEndpointReader.Read`](xref:RDCore.Web.Endpoints.RDWebEndpointReader.Read*)|Reads a module's endpoints from its parse: one for each HTTP method annotation of each public procedure, in the order they are written.|

---
## Tests

|Rule|Test|
|---|---|
|`'@HttpGet` serves `GET`, on the controller's route and its own|`RDWebEndpointTests.AnHttpGetAnnotation_ServesTheProcedureForGet_OnTheControllersRouteAndItsOwn`|
|A parameter of a `GET` that no address can give a value to is `RDW00010`, an error in the editor, and refuses the start|`RDWebClassParametersTests.AParameterNoAddressFills_IsAnErrorInTheEditor_AndRefusesTheStart`, `RDWebClassParametersTests.AGetOfABlockOfAFile_IsReportedAtItsLine_AndTheStartNamesTheBlock`, `RDWebHostApplicationTests.AGetWithAParameterOfAClass_IsAStartupError_BeforeProgramRun_AndMakesNoMachine`|
|A parameter that an address or RDWeb fills, or that the procedure runs without, is allowed|`RDWebClassParametersTests.AParameterAnAddressOrRDWebFills_IsLeftAlone_AndNoSchemaIsAskedFor`, `RDWebClassParametersTests.AParameterTheProcedureRunsWithout_IsLeftAlone_AndNoSchemaIsAskedFor`, `RDWebClassParametersTests.AnEnum_OrATypeThatDidNotResolve_IsLeftAlone`|
|`'@HttpPost` serves `POST`|`RDWebEndpointTests.AnHttpPostAnnotation_ServesTheProcedureForPost`|
|`'@HttpPut`, `'@HttpPatch`, `'@HttpDelete`, `'@HttpHead` and `'@HttpOptions` serve their methods|`RDWebEndpointTests.EachRestVerbsAnnotation_ServesTheProcedureForItsMethod_OnItsRoute`|
|A request of each method runs the controller's action, with the body its method binds, and its value is the response|`RDWebHostDispatchTests.ARequestOfEachVerb_RunsTheControllersActionOfItsAnnotation_WithTheBodyItBinds_AndItsValueIsTheResponse`, and in RD-VBA, from a composed project: `RDWebHostedControllerTests.EachVerbsAction_RunsInRDVBA_WithTheBodyItsVerbBinds_AndItsValueIsTheResponse`, `RDWebHostedControllerTests.AHeadOfAnAction_RunsIt_AndAnswersItsStatusWithNoBody`|
|Names are compared without regard to case|`RDWebEndpointTests.AnAnnotationName_IsComparedWithoutRegardToCase`|
|Another annotation declares no endpoint|`RDWebEndpointTests.AnAnnotationOfNoHttpMethod_DeclaresNoEndpoint`|
|The body parameter of a `POST`, a `PUT` and a `PATCH`; none for a `GET`, a `HEAD`, an `OPTIONS`, or a `DELETE` without `'@FromBody`|`RDWebEndpointTests.ThePostBody_BindsTheFirstParameterTheRouteDoesNotBind`, `RDWebEndpointTests.APutOrPatchBody_BindsTheFirstParameterTheRouteDoesNotBind_AsAPostsDoes`, `RDWebEndpointTests.APostWhoseRouteBindsEveryParameter_HasNoBodyParameter`, `RDWebEndpointTests.AGetDeleteHeadOrOptions_WithNoFromBody_HasNoBodyParameter`|
|Another method answers `405` and runs nothing|`RDWebEndpointsHostingTests.AnEndpoint_ServesOnlyItsOwnMethod`|
|`'@FromBody` names the body parameter of a `POST`, a `PUT`, a `PATCH` and a `DELETE`; a `GET`, a `HEAD` and an `OPTIONS` bind none|`RDWebEndpointTests.TheBody_BindsTheParameterFromBodyNames_InTheSpellingOfTheProcedure`, `RDWebEndpointTests.AGetHeadOrOptions_BindsNoBody_WhateverFromBodyNames`, `RDWebEndpointReaderTests.AFromBodyAnnotationOfAProcedure_NamesTheBodyParameterOfItsPost_AndItsGetBindsNone`|
|A `'@FromBody` the request cannot bind is an error|`RDWebEndpointTests.AFromBodyParameterTheRequestCannotBind_IsAnEndpointException_NamingIt`|
|The body binds the parameter `'@FromBody` names; the query string binds the others|`RDWebEndpointsHostingTests.APostedJsonBody_BindsTheParameterFromBodyNames_AndTheQueryStringStillBindsTheOthers`|
|A module is read: a controller's procedures are its endpoints|`RDWebEndpointReaderTests.AnHttpGetProcedureOfAController_IsAnEndpoint_OnTheControllersRouteAndItsOwn`, `RDWebEndpointReaderTests.AModuleThatIsNoController_DeclaresNoEndpoint`|
|A controller serves its endpoints with a default instance or without; a predeclared class that is not a controller declares none|`RDWebEndpointReaderTests.AController_ServesItsEndpoints_WhetherOrNotItHasADefaultInstance`, `RDWebEndpointReaderTests.AClassWithADefaultInstanceThatIsNoController_DeclaresNoEndpoint_AndIsNoError`|
|`'@Controller` only in the declarations section, or above a block's header|`RDWebEndpointReaderTests.AControllerAnnotationAfterTheFirstProcedure_DoesNotMakeTheModuleAController`, `RDWebEndpointReaderTests.InAFileOfBlocks_AControllerAnnotationAboveABlocksHeader_MakesThatBlocksModuleAController`|
|What follows an annotation on its line is read, or stops the host|`RDWebEndpointReaderTests.WhatFollowsAnAnnotation_IsRead_OrIsAStartupError_NeverDropped`, `RDWebServiceReaderTests.TextLeftOverAfterAServiceAnnotation_IsAStartupError_ThatNamesTheAnnotationInIt`|
|Text that names one of RDWeb's annotations stops the host on any line of a module that serves an endpoint, and in no other block of the file|`RDWebEndpointReaderTests.TextThatNamesAnAnnotation_IsAStartupError_WhereverItIsWritten_InAModuleThatServesAnEndpoint`, `RDWebEndpointReaderTests.InAFileOfBlocks_TextThatNamesAnAnnotation_IsAStartupError_OnlyInTheBlockThatServesAnEndpoint`|
|Text after another extension's annotation stops the host only where it names one of RDWeb's|`RDWebEndpointReaderTests.TextAfterAnAnnotationThatIsNotRDWebs_IsAStartupError_OnlyWhereItNamesOneOfRDWebs`|
|Only a public `Sub` or `Function` serves an endpoint|`RDWebEndpointReaderTests.AProcedureThatIsNotPublic_ServesNoEndpoint`, `RDWebEndpointReaderTests.AProcedureWithAnImplicitAccessModifier_IsPublic_AndASubServesAnEndpointToo`|
|One endpoint per HTTP method annotation, in the order written|`RDWebEndpointReaderTests.EachHttpMethodAnnotationOfAProcedure_IsAnEndpoint_InTheOrderWritten_AndOtherAnnotationsAreNone`|
|`'@KeptMachine` keys each endpoint of its controller; `'@NewMachine` marks only its own|`RDWebEndpointReaderTests.AKeptMachineAnnotationOfAController_KeysEachOfItsEndpoints_AndNewMachineMakesTheMachineOnlyWhereItIsWritten`, `RDWebEndpointReaderTests.AControllerWithoutKeptMachine_KeysNoEndpoint`, `RDWebEndpointTests.AnEndpointThatMakesTheMachine_SaysSo`|
|The key need not be a parameter of the procedure, and binds one of its name|`RDWebEndpointTests.TheMachinesKey_NeedNotBeAParameterOfTheProcedure_AndThePostBodyBindsTheFirstParameterAfterIt`, `RDWebEndpointTests.TheMachinesKey_BindsTheProcedureParameterOfItsName_WhenTheProcedureHasOne`, `RDWebEndpointTests.AnotherRouteParameterOfAKeptMachinesEndpoint_StillNamesAParameterOfTheProcedure`|
|A key the route lacks, or `'@NewMachine` without `'@KeptMachine`, is an error|`RDWebEndpointTests.AMachinesKeyThatIsNoParameterOfTheRoute_IsAnEndpointException_NamingIt`, `RDWebEndpointTests.AnEndpointThatMakesAMachine_WithNoKeyToMakeItFor_IsAnEndpointException`, `RDWebEndpointReaderTests.NewMachineInAControllerWithoutKeptMachine_IsAnEndpointException`|
|A class with `'@Service` is a scoped service of its own name; the first argument is its name, the second its lifetime, in any case|`RDWebServiceReaderTests.AClassWithAServiceAnnotation_IsAScopedService_OfItsOwnName`, `RDWebServiceReaderTests.AServicesName_IsItsFirstArgument_AnInterfaceTheClassImplements`, `RDWebServiceReaderTests.AServicesLifetime_IsItsSecondArgument_InAnyCase`, `RDWebServiceReaderTests.AServicesName_IsComparedWithoutRegardToCase`|
|A lifetime that is none of the three, a type the class does not implement, or a `'@Service` in a standard module is an error|`RDWebServiceReaderTests.AnUnknownLifetime_IsAServiceException_ThatNamesTheClassAndTheLifetime`, `RDWebServiceReaderTests.AServiceNamedForATypeTheClassDoesNotImplement_IsAServiceException_ThatNamesTheClassAndTheType`, `RDWebServiceReaderTests.AServiceAnnotationInAStandardModule_IsAServiceException_ThatNamesTheModule`|
|A service of a class with a default instance is made by its factory|`RDWebServiceReaderTests.AServiceIsMadeByItsFactory_OnlyWhenItsClassHasADefaultInstance`|
|Two classes of one service name are an error; distinct names are kept in order|`RDWebServiceReaderTests.TwoClassesOfOneServiceName_InAnyCase_AreAServiceException_ThatNamesBothClassesAndTheName`, `RDWebServiceReaderTests.ServicesOfDistinctNames_AreKept_InTheOrderTheyAreGiven`|
|An endpoint's policies are its controller's `'@Authorize`, then its own, in the order written; `'@AllowAnonymous` is either's|`RDWebEndpointReaderTests.AnEndpointsPolicies_AreItsControllersAuthorize_ThenItsActions_InTheOrderWritten_AndAllowAnonymousIsEithers`|
|An argument written as a name is its text, and one past the last parameter is not read|`RDWebEndpointReaderTests.AnArgumentWrittenAsAName_IsReadAsItsText_AndOneMoreThanTheAnnotationTakes_IsNotRead`|
|A `'@KeptMachine` key left out or written as a number is `RDW00008`; a string or a name is not|`MalformedKeptMachineKeyTests.AKeyLeftOutOrWrittenAsANumber_IsReportedAsAnError`, `MalformedKeptMachineKeyTests.AKeyWrittenAsAStringOrAName_IsNotReported_NorAnArgumentPastIt`|
|The message of `RDW00008` says to write a colon, except at text that names an annotation|`MalformedKeptMachineKeyTests.TheMessage_SaysToWriteAColon_ExceptAtTextThatNamesAnAnnotation`|
|An illegal `'@Authorize` is `RDW00009` and refuses the start, only in a module that serves an endpoint|`RDWebIllegalAuthorizeTests.AnIllegalAuthorize_IsAnErrorInTheEditor_AndRefusesTheStart`, `RDWebIllegalAuthorizeTests.EachTypeCharacter_MakesTheNameMalformed_InBracketsToo`, `RDWebIllegalAuthorizeTests.OfTwoAuthorizesWrittenAlike_OnlyTheUnattachedOneIsIllegal`, `RDWebIllegalAuthorizeTests.InAModuleThatServesNoEndpoint_NoAuthorizeIsIllegal`|
|An `'@Authorize` attached to a declaration that serves no endpoint is illegal|`RDWebIllegalAuthorizeTests.AnAuthorizeOfADeclarationThatServesNoEndpoint_IsIllegal`|
|An `'@Authorize` written with `'@Controller` directly above an action is illegal|`RDWebIllegalAuthorizeTests.AnAuthorizeWithTheControllerAboveAnAction_IsIllegal`, `RDWebIllegalAuthorizeTests.AnAuthorizeThatOnlyLooksToBeBesideTheController_IsLegal`|
|An `'@Authorize` under a controller's `'@AllowAnonymous` is illegal|`RDWebIllegalAuthorizeTests.AnAuthorizeUnderTheControllersAllowAnonymous_IsIllegal`, `RDWebIllegalAuthorizeTests.InABlockUnderAllowAnonymous_AnAuthorize_IsIllegal`, `RDWebIllegalAuthorizeTests.AnAllowAnonymousThatCancelsNoAuthorize_IsNotReported`|
|A legal `'@Authorize` protects what it is written on; an annotation of another name is none|`RDWebIllegalAuthorizeTests.ALegalAuthorize_ProtectsWhatItIsWrittenOn_AndIsNotReported`, `RDWebIllegalAuthorizeTests.AnAuthorizeOfTheModule_AboveADeclaration_ProtectsEachEndpoint`, `RDWebIllegalAuthorizeTests.AnAnnotationOfAnotherName_IsNoAuthorize_AndIsNotReported`|
|Text that names `'@Authorize` is `RDW00009`, once for its line|`RDWebIllegalAuthorizeTests.TextThatNamesAuthorize_IsAnErrorInTheEditor_AtTheText`, `RDWebIllegalAuthorizeTests.TextAfterTwoAnnotationsOfALine_IsReportedOnce`|
|In a file of blocks, an `'@Authorize` outside the blocks is illegal when a block serves an endpoint and the file's own module serves none|`RDWebIllegalAuthorizeTests.InAFileOfBlocksWhoseOwnModuleServesNoEndpoint_AnAuthorizeOutsideTheBlocks_IsAnError`, `RDWebIllegalAuthorizeTests.InAFileOfBlocksWhoseOwnModuleServesNoEndpoint_AnAuthorizeWithCodeOfThatModule_IsAnError`, `RDWebIllegalAuthorizeTests.InAFileOfBlocksThatServesNoEndpoint_NoAuthorizeIsIllegal`, `RDWebExtensionTests.TheExtensionsHandler_ReportsAnAuthorizeAboveABlocksHeader_InTheFilesOwnModule`|
|A block's `'@Authorize` is the block's|`RDWebIllegalAuthorizeTests.InAFileOfBlocks_AnAuthorizeOfABlock_OrInOneThatServesNoEndpoint_IsNoError`, `RDWebIllegalAuthorizeTests.InABlockThatServesAnEndpoint_AnIllegalAuthorize_IsAnError_ThatNamesTheBlock`|
|The `'@Authorize` of a file's own controller is legal, except on the header line of a block that serves an endpoint|`RDWebIllegalAuthorizeTests.InAFileOfBlocks_TheAuthorizeOfTheFilesOwnController_IsLegal`, `RDWebIllegalAuthorizeTests.InAFileOfBlocks_AnIllegalAuthorizeOfTheFilesOwnController_IsReportedOnce`|
