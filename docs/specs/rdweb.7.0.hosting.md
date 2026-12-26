# 7.0 Hosting

An RDCore.Web application is an ASP.NET Core application: it maps the endpoints of its controller modules into its routing, and a pool of machines serves
them ([ASP.NET Core fundamentals](https://learn.microsoft.com/aspnet/core/fundamentals/)).

---
## 7.1 Mapping Endpoints

### Syntax

```csharp
// program: the application's composed program, such as the composition `rdc compose` wrote (ComposedProgramFile.LoadAsync, RDCore.Runtime.Hosting).
var endpoints = RDWebEndpointReader.Read(program);
await using var pool = await RDWebMachinePool.StartAsync(program, new RDWebMachinePoolOptions(), cancellationToken);
app.MapRDWebEndpoints(endpoints, pool);
```

`MapRDWebEndpoints` returns a builder of the conventions of every endpoint it mapped, such as an authorization policy
([Minimal APIs](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)).

### Runtime Semantics

Each endpoint is mapped to its route ([§3.0](rdweb.3.0.routes.md)) and its HTTP method. Its display name is the method, the route and the procedure, such as
`GET api/orders/{id} (OrdersController.Find)`.

A request to an endpoint:

1. binds the procedure's arguments from its route values, query string and body ([§4.0](rdweb.4.0.binding.md));
2. runs the procedure on a machine of the pool ([§6.1](rdweb.6.0.machines.md#61-the-machine-pool));
3. answers with how the procedure ended ([§5.0](rdweb.5.0.responses.md)).

A request to an endpoint's route with another HTTP method answers `405 Method Not Allowed`, and runs nothing.

---
## 7.2 The RDCore.Web Host

### Runtime Semantics

`RDCore.Web.Host` runs one of three ways.

|Started|It is|
|---|---|
|By the RDCore platform, with the pipe the platform names|The RDWeb extension: it reports the `RDW` diagnostics of the documents the language server sends it, each linked to its page ([Diagnostics](../diagnostics/rdw00001.md)).|
|By itself, as the external host of its machines|The process that makes their forms, the objects of automation servers and their native calls. A deployed host needs no `rdc` beside it.|
|Any other way|An ASP.NET Core application that serves the files of its web root ([§7.5](#75-static-files)), `index.html` at the root, and the program its configuration names.|

The host is started from the application's folder, which is its content root: its web root, its `appsettings.json` and the relative paths of the command line
are there. The configuration is ASP.NET Core's, over the host's own settings. Where two sources give a key, the later one wins:

1. the `appsettings.json` beside the host, in its own folder;
2. `appsettings.json` in the application's folder, then `appsettings.{Environment}.json`;
3. `{ApplicationName}.settings.json` in the application's folder, then `{ApplicationName}.settings.{Environment}.json`;
4. environment variables;
5. the command line.

The host has no `UserSecretsId`, so it loads no user secrets.

The host reads these keys:

|Key|Meaning|
|---|---|
|`RDWeb:Composition`|The program the host serves: the composition file that `rdc compose` wrote. A relative path is relative to the current directory. Without it, the host serves its static files only.|
|`RDWeb:Pool`|The options of the machine pool ([§6.1](rdweb.6.0.machines.md#61-the-machine-pool)), such as `RDWeb:Pool:MaxMachines`.|
|`RDWeb:KeptMachines`|The options of the kept machines ([§6.2](rdweb.6.0.machines.md#62-kept-machines)), such as `RDWeb:KeptMachines:IdleTimeout`.|
|`RDWeb:Http`|The options of the `HttpClient` module and its credentials ([§10.6](rdweb.10.0.http-client.md#106-host-options)), such as `RDWeb:Http:DefaultTimeoutMs`.|
|`RDWeb:Data`|The databases of the `Databases` module, a section each ([§11.7](rdweb.11.0.databases.md#117-host-options)).|
|`RDWeb:OpenApi`|Whether the host serves the OpenAPI document of the endpoints and its Swagger UI page ([§9.0](rdweb.9.0.openapi.md)): by default in the Development environment only.|
|`RDWeb:Authentication`|The authentication schemes, a section each ([§7.4](#74-authentication)).|
|`RDWeb:ForwardedHeaders:KnownProxies`|The addresses of the proxies, besides loopback, whose `X-Forwarded-For` and `X-Forwarded-Proto` headers the host believes ([§7.4](#74-authentication)): comma-separated.|
|`RDWeb:StaticFiles:HtmlPages`|Whether `/about` serves `about.html`, and an address that matches nothing shows `404.html` ([§7.5](#75-static-files)): `false` by default.|
|`RDWeb:StaticFiles:ImmutableFolder`|The folder of the web root whose files browsers keep for a year ([§7.5](#75-static-files)): none by default.|
|`RDWeb:ResponseHeaders`|The site's own response headers, a name and a value each ([§7.6](#76-response-headers)).|
|`webroot`|The folder of the static files: `wwwroot` by default.|

Given a composition, the host loads the program, runs `Program.Run` and plans each endpoint's run ([§7.3](#73-the-request-dispatch)), and maps the
endpoints of its controller modules ([§7.1](#71-mapping-endpoints)) before it serves any request. Its pool makes its `MinMachines` machines after that:
a program that cannot be served makes none. A controller module that declares an endpoint that cannot be served stops the host before it starts
([§2.0](rdweb.2.0.annotations.md)), and so does a startup error ([§7.3](#73-the-request-dispatch)).

Each request runs its action in RD-VBA, on a machine of the program: the action's value is the response's body
([§5.1](rdweb.5.0.responses.md#51-returned-values)), and a run-time error is a `500` with problem details, which give its number in the Development
environment only ([§5.2](rdweb.5.0.responses.md#52-run-time-errors)), unless the program's [exception handler](#errors-of-every-controller) answers it.
A value that does not fit its parameter is a `400` ([§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert)).

```
RDCore.Web.Host --RDWeb:Composition bin/Debug/NavalBattle.rdcomposition --webroot web/dist --urls http://localhost:5000
```

### Memory

The host uses .NET's server garbage collector, as ASP.NET Core applications do. That collector can keep a heap for each processor, and the memory that a
burst of requests took can stay with the process after the burst.

On a server with little memory, set the environment variable `DOTNET_gcServer` to `0` before the host starts. .NET then uses its workstation collector, which
holds much less memory and can answer fewer requests under a heavy load. It is
[a setting of .NET](https://learn.microsoft.com/dotnet/core/runtime-config/garbage-collector), not of the host: `appsettings.json` and the command line do not
set it.

Each machine takes memory too. `RDWeb:Pool:MaxMachines` limits those of the pool ([§6.1](rdweb.6.0.machines.md#61-the-machine-pool)), and
`RDWeb:KeptMachines:MaxMachines` the kept ones ([§6.2](rdweb.6.0.machines.md#62-kept-machines)).

### Execution Policy

The program runs under the execution policy of the platform that composed it: `rdc compose` writes the policy of its `platform-settings.json` into the
composition, and the host adds none of its own. A changed policy applies once the program is composed again.

|The program calls|Then|
|---|---|
|A member of a category the policy blocks (`Block`), such as `Environ` or `Shell`|Run-time error 70, *Permission denied*, which the program can handle ([§5.2](rdweb.5.0.responses.md#52-run-time-errors)).|
|A member of a category the policy halts (`Halt`)|The call is not made and the program stops, whatever error handler it has.|
|A `Declare` procedure the policy allows|It runs in the machines' external host, also when the policy trusts its library: the host runs no native code in its own process.|

> [!IMPORTANT]
> A program reads the environment variables of the host's process with `Environ`, and a deployment keeps its connection strings and keys there. The policy
> allows every category by default and the host adds no restriction: only a policy that sets the `Environment` category to `Block` or `Halt`, in the platform
> that composed the program, stops it.

`Program.Run` is given these variables too, in its configuration ([§10.4](rdweb.10.0.http-client.md#104-credentials)).

---
## 7.3 The Request Dispatch

### Static Semantics

`RDWeb` is a library of the RDCore.Web extension. A project references it by name, as it references any library of the platform, and
`rdc compose` writes its description into the composition's `Symbols` folder. The host gives the library to every machine of the program it serves; a
host that does not give it refuses the composition, naming the library. The objects the library makes (`Result`, `RequestContext`, `ClaimsUser`, the
builders) are objects of the session, which RD-VBA code holds and compares as it does its own.

The host serves a program with the RDWeb library's dispatch when the program has `Program.Run`, a `'@Service` class
([§2.7](rdweb.2.0.annotations.md#27-service)), a controller class with a default instance or that implements `IRequestHook` or `IErrorHook`, an
action with a `RequestContext` or an `RDWeb.Configuration` parameter, or an action declared `As RDWeb.Result` ([§5.4](rdweb.5.0.responses.md#54-results)). It serves any other
program as each endpoint's procedure alone ([§7.1](#71-mapping-endpoints)).

`Program.Run` is the program's entry point: a public `Sub Run` of the standard module `Program`. The host runs it once at startup, on a machine of its
own that it disposes of once `Run` returns. `Run` is given a `WebApplicationBuilder` that the RDWeb library makes from the host's configuration (each key
that has a value, as a string), and records the application with it. A `Run` that declares no parameter is given none, and records nothing.

|With the builder|`Program.Run` records|
|---|---|
|`Services.AddScoped`, `Services.AddTransient`, `Services.AddSingleton`|A service: its name, the type a parameter declares, and the class or the `Module.Function` that makes one, each in text ([Registering a Service](#registering-a-service)). It wins over a `'@Service` class of its name.|
|`UseFilter`|A filter: a `Module.Function` that runs before each controller, in the order the filters are added.|
|`UseExceptionHandler(Handler)`|The exception handler: one `Module.Function` that answers the run-time errors no controller answered ([Errors of Every Controller](#errors-of-every-controller)). An empty name, or a second call, is error 5.|
|`Authentication.JwtBearer(Name)`, `Authentication.OpenIdConnect(Name)`|A scheme the host's configuration declares, by its name and its kind ([§7.4](#74-authentication)).|
|`Authorization.AddPolicy(Name, [RequiredRole], [RequiredClaim], [ClaimValue], [Scheme])`|A policy that `'@Authorize` names ([§2.9](rdweb.2.0.annotations.md#29-authorize-and-allowanonymous)): a user signed in by its scheme or one another policy of the endpoint names, or, when none names one, by the default scheme, who has the role and the claim, of the value when one is given. A policy needs a name, and a role, a claim or a scheme; a value needs its claim. Otherwise, error 5.|
|`Configuration`|Nothing: it reads the host's configuration.|

#### Registering a Service

```vb
services.AddScoped "IClock", "SystemClock"
services.AddScoped "IClock", "Factories.Clock"
```

`AddScoped`, `AddTransient` and `AddSingleton` each require two arguments: `Name`, the service, and `Factory`, what makes it.

`Name` is text: the type that a parameter declares. A parameter names a service by the last part of its type, so `"Shop.IPrices"` is the service
`IPrices`. An object as `Name`, such as `AddScoped IClock, "SystemClock"`, is error 5.

|`Factory`|`AddScoped`, `AddTransient`|`AddSingleton`|
|---|---|---|
|`"SystemClock"`, a class|RDWeb makes each object with the class's `Create`, or with `New` when it has none.|The same, one object for as long as [Lifetimes](#lifetimes) says.|
|`"Factories.Clock"`, a function|The function makes each object.|The same, one object for as long as [Lifetimes](#lifetimes) says.|
|`SystemClock`, a class's default instance|RDWeb reads its class, as if it were named in text. Values that `Run` set on it are not kept.|The service is an object of its class, which each machine makes with `New`. The class has no variables of its own; otherwise the host refuses to start.|
|`New SystemClock`, or any other object|Error 5: values set on the object would be lost.|The same, under the same condition.|

`Program.Run` runs on a machine of its own, and its objects end with that machine. A class with no variables behaves the same on every machine, so each
machine makes an object of its own, with `New`: `Create` is not called. A module-level variable, `WithEvents` included, a `Static` local variable and a
`Static` procedure are variables of the class.

The class is a class module of the program that is the class `Name` names, or names it in an `Implements` statement. The function is a public `Function`
of a standard module, named with its module.

A class named in text is made by its public `Create` function, run on its default instance (`VB_PredeclaredId = True`,
[**MS-VBAL §5.2.4.1.2** Default Instance Variables Static Semantics](https://learn.microsoft.com/openspecs/microsoft_general_purpose_programming_languages/ms-vbal/189fb41b-cc3a-4999-a6d2-ba89f72d2870)).
The parameters of `Create` are given services, as those of any factory are. A class with no `Create` is made with `New`.

When the class has no default instance, the return type of `Create` decides. The host refuses to start when `Create` is a public `Function` declared as the
class or as an interface it implements: it makes the object, and it cannot run. With any other `Create`, a `Sub` or a `Function` of another type, the class
is made with `New`.

A class written without quotes makes its default instance on the machine that runs `Run`, and its `Class_Initialize` runs the first time `Run` names it.
The host lets go of that object with the machine, before it serves a request.

The editor reports a registration that provides nothing ([RDW00011](../diagnostics/rdw00011.md)): a class or a function that the program does not have,
one that does not give the service, a class whose `Create` has no default instance to run on, or an object that `AddSingleton` cannot take.

When two registrations have one name, the last one is the service.

#### Lifetimes

A service's lifetime says when another object of it is made:

|Lifetime|Objects|
|---|---|
|`Scoped`|One per request: each parameter that needs it in the request's run is given the same object.|
|`Transient`|One for each parameter that needs it.|
|`Singleton`|One per machine, kept between requests. A pool machine's reset after each request lets go of it ([§6.1](rdweb.6.0.machines.md#61-the-machine-pool)), so a singleton outlives a request only on a kept machine ([§6.2](rdweb.6.0.machines.md#62-kept-machines)). A singleton is given only singletons and the host's configuration.|

An ASP.NET Core singleton is one object for the whole application. A counter or a cache in an RDWeb singleton is empty again at the pool's next request.

Each parameter of a factory, a filter or a service's function is given the service its declared type names, made first. Two types of the
library need no registration, and an action's parameter is given them too. Neither the route, the query string nor the body binds such a parameter.

|Declared as|Given|
|---|---|
|`RDWeb.RequestContext`|The request's context. A singleton cannot take it.|
|`RDWeb.Configuration`|The host's configuration, every setting of it, as `Program.Run` reads it with `builder.Configuration`: `settings.Item("Mail:Host")` is the setting's value, a string, or `Empty` for a key with no value.|

Without `RDWeb.`, each name is the library's class unless the program has a module of that name, or the module that declares the parameter has an `Enum` or
a `Type` of that name. The host reads its configuration once, when it starts: a setting that changes later is read at the next start.

A parameter of a class named `RequestContext` or `Configuration` in a referenced project is declared with that project's name, as in
`As Common.Configuration`. RDWeb takes the name alone for the library's class. When the `.rdproj` lists that project before `RDWeb` in `References`, the
name alone declares the project's class, and a request that needs the parameter answers `500` with run-time error 13.

### Runtime Semantics

A request is one run on one machine, in this order:

1. its `RequestContext`, made from its method, path, headers and user. It has every header of the request, `Authorization` and `Cookie` included. The
   user's roles are the values of the claims of each identity's own role claim type, so `ClaimsUser.IsInRole` answers what ASP.NET Core's
   `ClaimsPrincipal.IsInRole` answers for the same user. Its claims are only those of the types its scheme's `Claims` lists ([§7.4](#74-authentication)).
   The user is that of this request, on a controller with `'@KeptMachine` too; what the program's code stores of it stays for its key's next caller;
2. the services the run needs, each before the one it is given to;
3. each filter, in order: one that returns `Nothing` lets the request go on, and one that returns a result answers the request, which skips to step 7;
4. the factory, for a controller class with a default instance ([§2.8](rdweb.2.0.annotations.md#28-controllerfactory));
5. `IRequestHook.OnRequest`, for a controller class that implements it: `Nothing` lets the request go on, and a result answers it, which skips to step 7;
6. the action, once the request's values are converted to its parameters' types. One that is missing or does not convert answers `400`
   ([§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert)), and `OnError` is not asked. When the action leaves a run-time error unhandled,
   `IErrorHook.OnError` of a controller class that implements it answers: a result is the
   response, and `Nothing` answers with the error's problem details ([§5.2](rdweb.5.0.responses.md#52-run-time-errors));
7. `RDWeb.Requests.ResponseOf`, given the run's value: a `Result` answers with its status, location and body, and any other value is the body. A `Sub`
   that returns no result answers `204 No Content`.

An error that a step leaves unhandled, other than the action's error that `OnError` answers, or an `End`, ends the run, and nothing after it
runs: the request answers with the run-time error ([§5.2](rdweb.5.0.responses.md#52-run-time-errors)), or with what the exception handler returns.

#### Errors of Every Controller

A program names one function that answers the run-time errors of every controller, as ASP.NET Core's `UseExceptionHandler` does for an application
([Handle errors in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/error-handling)):

```vb
' Program.bas
Public Sub Run(ByVal builder As RDWeb.WebApplicationBuilder)
    builder.UseExceptionHandler "Errors.AnswerTo"
End Sub

' Errors.bas
Public Function AnswerTo(ByVal request As RDWeb.RequestContext, ByVal number As Long, ByVal description As String) As RDWeb.Result
    Select Case number
        Case RDWeb.DataError.dataUnavailable, RDWeb.DataError.dataTimeout
            Set AnswerTo = RDWeb.Results.Status(503, "unavailable")
        Case RDWeb.DataError.dataConflict
            Set AnswerTo = RDWeb.Results.Status(409, "tryAgain")
    End Select
End Function
```

The function is a public `Function` of a standard module, declared `As RDWeb.Result`, with three parameters: an `RDWeb.RequestContext`, a `Long` and a
`String`. Their names are the program's own. It takes no service.

A controller's `OnError` is asked first. The function is asked about every run-time error that leaves a request's run unanswered: one of the action, of
a filter, of a service's factory or `Class_Initialize`, of the controller's factory, of `OnRequest`, of the conversion of the returned value, and one
that `OnError` leaves unanswered or raises itself. A value of the request that is refused with `400`
([§4.4](rdweb.4.0.binding.md#44-values-that-do-not-convert)) is not such an error, and the function is not asked.

The function runs in a run of its own, on a machine of the pool, with that run's own deadline ([§6.1](rdweb.6.0.machines.md#61-the-machine-pool)). This
is so for a controller with `'@KeptMachine` too. It reads the failed request's method, path, headers and user, the error's number and its description,
and none of the variables or objects of the run that failed.

|The function|The request answers|
|---|---|
|Returns a result|The result, whatever its status.|
|Returns `Nothing`|What it answers without the function: the error's `500` ([§5.2](rdweb.5.0.responses.md#52-run-time-errors)).|
|Raises an error, runs `End`, runs past its deadline, or finds no free machine|The first error's `500`. The function is not asked again.|

It is not asked about an outcome with no error number: an `End`, an interrupted run, a `503`, a procedure not found, or code that is not
implemented. It is not asked either when the visitor has left, nor about an error in `Program.Run`, which stops the host's start.

> [!IMPORTANT]
> A function that sends back the `description`, a header of the request (`Authorization` and `Cookie` are among them) or a claim of the user sends
> it to the visitor, in every environment. Answer with a fixed text, chosen from the number.

Each error the function is asked about is logged once ([§5.2](rdweb.5.0.responses.md#the-log)). Each such request costs a second run. A function that
reads a database while the database fails waits for its timeout again.

A startup error stops the host before it serves anything, and its pool makes no machine. Its message names what is wrong:

|Startup error|Fix|
|---|---|
|`Program.Run` does not run to its end: it leaves an error unhandled, or runs `End`.|For an error, the message has its number and description: correct the call, or handle the error. Remove `End`.|
|A parameter's declared type names no service.|Register the service in `Program.Run`, or declare it with `'@Service`.|
|A parameter of a factory, a filter or a service is not of an object type ([RDW00006](../diagnostics/rdw00006.md)).|Declare it as the service's class or interface.|
|Services need each other, so none of them can be made first.|Break the cycle.|
|A `Singleton` is given a `Scoped` or a `Transient` service.|Make that service a `Singleton`, or the singleton shorter-lived.|
|A factory is not a public `Function` of its class, or a filter, a registration or the exception handler names no public `Function` of a standard module.|Name a public `Function`, with its module: `"Factories.Clock"`.|
|The exception handler is not declared `As RDWeb.Result`, or its parameters are not an `RDWeb.RequestContext`, a `Long` and a `String`, in that order.|Declare it as [Errors of Every Controller](#errors-of-every-controller) does.|
|A registration names a class that is not a class module of the program, such as one of a project it references.|Register a class of the program, or a function of a standard module that makes the object.|
|A registration names its service with an object: `AddScoped IClock, "SystemClock"`.|Write the name in quotes: `"IClock"`.|
|`AddScoped` or `AddTransient` is given an object that isn't its class's default instance: `New SystemClock`.|Write the class's name in quotes: `"SystemClock"`.|
|A service, a filter, a scheme, a policy or the exception handler has no name, a service has no factory, a policy requires nothing, or a claim value has no claim.|Give what the message names. A setting that has no value is `Empty`, which counts as an empty string.|
|`UseExceptionHandler` is called a second time.|Call it once: a program names one exception handler.|
|`AddSingleton` is given an object of a class with variables of its own.|Write the class's name in quotes, or name a function that makes the object.|
|A registration names, in text, a class with no default instance whose `Create` makes its object.|Set `VB_PredeclaredId = True` in the class, or name a function that makes the object.|
|A registration names a class that is not of the service's type.|Add `Implements` and the interface to the class, or register the class under its own name.|
|`Program.Run` names an authentication scheme that the host's configuration does not declare, or declares as another kind.|Declare it in `RDWeb:Authentication` ([§7.4](#74-authentication)), with its kind.|
|The host's configuration declares a scheme that `Program.Run` does not name, or the program has no `Program.Run`.|Name it in `Program.Run`, or remove its section.|
|No policy of an endpoint's `'@Authorize` names a scheme, the endpoint has no `'@AllowAnonymous`, and the host has no default scheme.|Declare one `JwtBearer` scheme, or name the scheme in a policy.|
|`'@Authorize` names a policy that `Program.Run` does not add.|Add the policy.|
|An annotation the host reads has a required argument left out, an argument written as a number or an expression, or text after it with no colon ([§2.0](rdweb.2.0.annotations.md)). The message names the annotation, its module or procedure, its line and how it differs.|Write the argument as a string or a name, `'@KeptMachine game`, and a comment after a colon, `'@KeptMachine game : one per game`.|
|The text after an annotation, with no colon, names one of RDWeb's annotations, on any line of a module that serves an endpoint, or after a `'@Service`: `'@Description "The orders" needs @Authorize "Admins"` ([§2.0](rdweb.2.0.annotations.md)). The message names both annotations, the module and the line.|Write the annotation it names on a comment line of its own, in the module's declarations section with a blank line under it, or directly above its procedure. If the text is only a comment, start it with a colon.|
|An `'@Authorize` is malformed or misleading, or protects no endpoint ([RDW00009](../diagnostics/rdw00009.md)). The message names the module, the line and the annotation as it is written, and says why it is illegal.|Write `'@Authorize "Admins"` with `'@Controller`, with a blank line under them, directly above the header of the controller's block, or directly above the action. Under a controller's `'@AllowAnonymous`, write `'@AllowAnonymous` only on the actions that any request may reach, or remove `'@Authorize`.|
|A parameter of a `GET` action has a type that no address can give a value to ([RDW00010](../diagnostics/rdw00010.md)). The message names the module, the line, the parameter and its type.|Declare values that an address can carry, or serve the action with `'@HttpPost`. An action that serves another method too is split in two. Take a service in the controller's factory.|
|A file has a `Partial` class or module, which RDWeb does not support. The message names the file and the module.|Write the whole module in one block, without `Partial`.|
|A policy names a scheme that `Program.Run` does not name.|Name the scheme.|
|A scheme's section is not valid ([§7.4](#74-authentication)), or `RDWeb:ForwardedHeaders:KnownProxies` holds a value that is not an IP address.|Fix the key the message names.|
|A database of `RDWeb:Data` has no `Provider` or `ConnectionString`, or a value of one of its keys is not valid ([§11.7](rdweb.11.0.databases.md#117-host-options)).|Fix the key the message names. The message names the database and the key, never the value.|
|A header of `RDWeb:ResponseHeaders` has a name or a value that cannot be sent, or is one the server writes itself ([§7.6](#76-response-headers)).|Fix or remove the header the message names. The message does not show its value.|
|`RDWeb:StaticFiles:ImmutableFolder` is `/`, the whole web root ([§7.5](#75-static-files)).|Name a folder of the web root.|

---
## 7.4 Authentication

### Static Semantics

Each authentication scheme is a section of the host's configuration, `RDWeb:Authentication:<name>`, and `Program.Run` names it with its kind. The host
registers the schemes from its configuration before `Program.Run` runs, then checks the two against each other ([§7.3](#73-the-request-dispatch)).
A deployment gives them in its environment or its `appsettings.{Environment}.json`.

|Key|Meaning|
|---|---|
|`Kind`|`JwtBearer`: the requests carry a bearer token of an OpenID Connect issuer. Required.|
|`Authority`|The issuer, an absolute `https` URL. Its metadata gives the keys that sign its tokens, and only that issuer's tokens are accepted. Required.|
|`Audiences`|The `aud` values accepted, comma-separated. Required.|
|`Claims`|The claim types RD-VBA reads of a user, comma-separated, such as `oid,tid,name,preferred_username`. Required: it has no default.|

```
RDWeb__Authentication__Extension__Kind=JwtBearer
RDWeb__Authentication__Extension__Authority=https://login.microsoftonline.com/<tenant>/v2.0
RDWeb__Authentication__Extension__Audiences=api://<application>
RDWeb__Authentication__Extension__Claims=oid,tid
```

The default scheme is the only `JwtBearer` scheme; with two or more there is none. It authenticates every request, and an endpoint with `'@Authorize`
whose policies name no scheme requires its user.

> [!NOTE]
> **Not implemented.** The kinds `OpenIdConnect` and `StripeSignature` are a startup error.

### Runtime Semantics

A token is validated against its scheme's issuer, keys and audiences, and its lifetime. The user's name is its `name` claim, and its roles are its
`roles` claim. A policy reads every claim of the token; RD-VBA reads only the types of its scheme's `Claims` ([§7.3](#73-the-request-dispatch)).

The host runs the request through these steps, in this order:

1. the site's response headers ([§7.6](#76-response-headers));
2. the forwarded headers: `X-Forwarded-For` and `X-Forwarded-Proto`, believed only from loopback and `RDWeb:ForwardedHeaders:KnownProxies`;
3. the page of an address, then the static files of its web root ([§7.5](#75-static-files));
4. routing;
5. authentication, by the default scheme;
6. authorization, by the endpoint's policies ([§2.9](rdweb.2.0.annotations.md#29-authorize-and-allowanonymous));
7. the endpoint, or the `404` of an address that matches none.

---
## 7.5 Static Files

### Static Semantics

```json
{
  "RDWeb": {
    "StaticFiles": {
      "HtmlPages": true,
      "ImmutableFolder": "assets"
    }
  }
}
```

Without these keys, the host serves its web root as ASP.NET Core does by default
([Static files in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/static-files)). They are read once, when the host starts.

### Runtime Semantics

With `HtmlPages`, a `GET` or a `HEAD` of an address finds its page:

|Address|Files|Answer|
|---|---|---|
|`/about`|`about.html`|The page, with no redirect.|
|`/about.html`|`about.html`|The page.|
|`/about/`|`about.html` only|`404`: a final `/` is a folder's address.|
|`/guides`|`guides/index.html` only|A redirect to `/guides/`, which serves it.|
|`/downloads`|`downloads.html` and a `downloads` folder|`downloads.html`. The folder's `index.html` is at `/downloads/`.|

The case of a file's name matters where it does for the file system: on Linux, `/About` does not find `about.html`.

A file wins over a route: with `orders.html`, a `GET` of `/orders` serves the page, and an action with `'@HttpGet("/orders")` does not run. A `POST` to that
address reaches its action.

> [!IMPORTANT]
> The files of the web root are served to everyone, before the user is known. `'@Authorize` does not protect a page, even at the address of its action: a
> private file does not belong in the web root.

With `HtmlPages`, a request that no file and no route answers is a `404`, whatever its method:

|The request|Answer|
|---|---|
|Its `Accept` header names `text/html`, as a browser's does when it opens an address|`404.html`, from the root of the web root. Without that file, an empty body.|
|Any other, such as a script's or an image's|Problem details, which do not repeat the address.|

Without `HtmlPages`, that `404` has an empty body. What a route answers is never replaced: an action's own `404`, a `401`, a `403`,
a `405` and a `500` stay as they are.

`ImmutableFolder` names one folder, such as `assets` or `static/assets`, and sets the `Cache-Control` header of every file:

|File|`Cache-Control`|A browser|
|---|---|---|
|In the folder|`max-age=31536000, immutable`|Keeps it for a year without asking again.|
|Any other|`no-cache`|Asks each time. The answer is `304 Not Modified` when the file has not changed.|

Only files whose name changes with their content, such as `index-DkT3x1aB.js`, belong in that folder. A browser that kept any other file shows it for up to a
year, and only a new name replaces it.

> [!NOTE]
> A file has changed when its date or its length has. A deployment that gives every file one fixed date can leave visitors with an old page.

---
## 7.6 Response Headers

### Static Semantics

`RDWeb:ResponseHeaders` holds the site's own headers, a name and its value each:

```json
{
  "RDWeb": {
    "ResponseHeaders": {
      "Content-Security-Policy": "default-src 'none'; script-src 'self'; frame-ancestors 'none'",
      "X-Content-Type-Options": "nosniff"
    }
  }
}
```

A later source of the configuration ([§7.2](#72-the-rdcoreweb-host)) replaces a header by its name, in any case, and an empty value removes it. The headers
belong in `appsettings.json` or on the command line: a shell or a service manager can refuse an environment variable with a `-` in its name.

These stop the host before it starts ([§7.3](#73-the-request-dispatch)):

- a name with a character that a header's name cannot have, such as a space, or with digits only;
- a section that is one text or a list, instead of a name and a value for each header;
- a value that is a list or an object, has a line break or another control character except a tab, or has a character that is not ASCII;
- `Transfer-Encoding` and `Content-Length`, which the server writes.

### Runtime Semantics

The headers are set before anything else runs, so a header that the host sets itself wins: the `Content-Type` and `Location` of an answer, or the
`Cache-Control` of an unmatched `404` and, with `ImmutableFolder`, of a file ([§7.5](#75-static-files)).

Every answer has them, except these:

- a request the server refuses, such as a `400` or a `413`, or a body cut short while an action reads it;
- the `400` of a host name that `AllowedHosts` does not list;
- the `500` of a .NET exception, and the page that shows that exception in the Development environment.

> [!WARNING]
> A `Cache-Control` in this section reaches the answers of every action, private ones included. One that lets caches keep them can show a user's data to
> another.

---
## Implementation

|Type or member|Role|
|---|---|
|[`MapRDWebEndpoints`](xref:RDCore.Web.Hosting.RDWebEndpointRouteBuilderExtensions.MapRDWebEndpoints*)|Maps each endpoint to its route and HTTP method, served by the pool.|
|[`RDWebMachinePool.StartAsync`](xref:RDCore.Web.Machines.RDWebMachinePool.StartAsync*)|Starts the pool the endpoints are served by.|
|[`RDWebEndpointReader`](xref:RDCore.Web.Endpoints.RDWebEndpointReader)|Reads the endpoints a module's annotations declare, or those of every module of a program.|
|`RDWebHostApplication`|The host's application, and the program it serves.|
|[`RDWebStartupException`](xref:RDCore.Web.Hosting.RDWebStartupException)|A startup error: what `Program.Run` recorded, or the services there are, cannot serve the program.|
|`RDWebLibraryFactory`|Makes the provider that runs the calls of the `RDWeb` library in a runtime session; the host gives it to every machine, and the environment host loads it from the extension's folder.|
|`RDWebStaticFiles`|Reads `RDWeb:StaticFiles`: finds the page of an address, sets how long a file is kept, and answers an address that matches nothing.|
|`RDWebResponseHeaders`|Reads and checks `RDWeb:ResponseHeaders`, and sets each header on every answer.|
|`RDWebAuthentication`|Reads the schemes of `RDWeb:Authentication`, and registers them before the application is built.|

---
## Tests

|Rule|Test|
|---|---|
|An endpoint serves only its own HTTP method|`RDWebEndpointsHostingTests.AnEndpoint_ServesOnlyItsOwnMethod`|
|Through a pool of one machine, every request is served|`RDWebEndpointsHostingTests.ThroughAPoolOfOneMachine_EveryRequestIsServed`|
|The host serves its page at the root|`RDWebHostApplicationTests.TheRoot_ServesThePage_WhichLoadsItsScript`|
|The host serves the page's script|`RDWebHostApplicationTests.ThePagesScript_IsServed`|
|Without a composition, the host loads no program and serves no endpoint|`RDWebHostApplicationTests.WithoutAComposition_TheHostLoadsNoProgram_AndServesNoEndpoint`|
|A composed RD-VBA project's actions run in RD-VBA: a `GET` with its route and query arguments, a `POST` with its JSON body as an object of its class, each value as the response|`RDWebHostedControllerTests.AGetAction_RunsInRDVBA_WithItsRouteAndQueryArguments_AndItsValueIsTheResponse`, `RDWebHostedControllerTests.APostAction_RunsInRDVBA_WithItsBodyAsAnObjectOfItsClass_AndTheObjectItReturnsIsTheResponse`|
|A run-time error of a composed project's action answers `500`, with its number in Development|`RDWebHostedControllerTests.ARunTimeErrorOfAnAction_IsA500_WithTheErrorsNumberInItsProblemDetails`|
|A composition is loaded from its full path, with the host as its machines' external host, and its endpoints are served|`RDWebHostApplicationTests.AComposition_IsLoadedFromItsFullPath_WithTheHostAsItsMachinesExternalHost_AndItsControllersEndpointsAreServed`|
|The host's own settings apply wherever it is started from, and the application's file and the command line win over them|`RDWebHostApplicationIntegrationTests.Integration_TheHostsOwnSettings_ApplyWhereverItIsStartedFrom_UnderTheApplicationsFile_WhichIsUnderTheCommandLine`|
|The pool's options are read from `RDWeb:Pool`|`RDWebHostApplicationTests.ThePoolsOptions_AreReadFromTheirSection`|
|A kept machine's endpoint is served by the kept machines, with the options of `RDWeb:KeptMachines`|`RDWebHostApplicationTests.AKeptMachinesEndpoint_IsServedByTheKeptMachines_WithTheOptionsOfTheirSection`|
|A program's endpoints are those of every module of its documents|`RDWebEndpointReaderTests.AProgramsEndpoints_AreThoseOfEveryModuleOfItsDocuments_BlocksIncluded_EachNamedAsItsDocumentNamesIt`|
|The extension reports the RDW findings, each linked to its page|`RDWebExtensionTests.TheExtensionsHandler_ReportsRDWebsFindings_EachLinkedToItsPage`|
|`Program.Run` runs once at startup, on a machine of its own, given the builder the library makes from the host's configuration|`RDWebHostDispatchTests.ProgramRun_RunsOnceAtStartup_OnAMachineOfItsOwn_GivenTheBuilderTheLibraryMakesFromTheHostsConfiguration`|
|A request is one run: its context, the services, the factory, the hooks, the action and `ResponseOf`|`RDWebHostDispatchTests.ARequest_IsOneRun_OfItsContext_TheServicesItsFactoryTakes_TheFactory_TheHooks_TheAction_AndResponseOf`|
|The request's context is made from its method, path and every header, a credential's included; an action's `RequestContext` parameter is given it|`RDWebHostDispatchTests.TheRequestsContext_IsMadeFromItsMethodPathAndHeaders_AndAnActionsRequestContextParameterIsGivenIt_NotTheQueryString`|
|`ClaimsUser.IsInRole` answers what the request's user's `IsInRole` answers|`RDWebCallProviderTests.IsInRole_ReadsTheUsersRoles_AsTheHostsUserIsInRoleReadsThem`|
|Each filter is a guard, in the order `Program.Run` added it|`RDWebHostDispatchTests.EachFilter_IsAGuard_InTheOrderProgramRunAddedIt_GivenTheServicesItTakes`|
|A scoped service is made once per request, a transient one once for each parameter|`RDWebHostDispatchTests.AServiceTwoParametersTake_IsMadeOnce_WhenScoped_AndOnceForEach_WhenTransient`|
|A program's `Program.Run` registers its services, which its controller's factory and its other services are given|`RDWebServicesIntegrationTests.AControllersCreate_IsGivenTheServicesProgramRunRegisters_EachMadeWithTheServicesItNeeds`|
|The next request of a machine is given a new object of a scoped service; a singleton's object is the same only on a kept machine|`RDWebServicesIntegrationTests.TheNextRequestOfAMachine_IsGivenTheSameObject_OnlyOfASingleton_OnAKeptMachine`|
|A service class is made by its `Create` on its default instance, or by `New`; a registration of its name wins|`RDWebHostDispatchTests.AServiceClass_IsMadeByItsCreate_OnItsDefaultInstance_OrByNew_AndARegistrationOfItsNameWins`|
|A class that `Program.Run` registers is made by its `Create`, or by `New`; the last registration of a name wins|`RDWebHostDispatchTests.AClassProgramRunRegisters_IsMadeByItsCreate_GivenItsServices_OrByNew_AndTheLastRegistrationOfANameWins`|
|A class that a registration names in text is made as its default instance's is, and a service's name is its last part|`RDWebHostDispatchTests.AClassProgramRunRegistersAsText_IsMadeByItsCreate_GivenItsServices_OrByNew_AndAServiceIsItsNamesLastPart`|
|A class named in text whose `Create` makes its object and has no default instance is a startup error, which the editor reports|`RDWebHostDispatchTests.AClassRegisteredAsText_WhoseCreateHasNoDefaultInstance_IsAStartupError_NamingTheAttribute`, `ServiceRegistrationTests.AClassWhoseCreateHasNoDefaultInstance_IsReported_WhenItIsNamedInText`|
|An object that `AddSingleton` is given is made with `New` on each machine; one whose class has variables of its own is a startup error|`RDWebHostDispatchTests.AnObjectThatIsASingleton_IsMadeWithNew_AndItsClassesCreateIsNotCalled`, `RDWebHostDispatchTests.AnObjectThatIsASingleton_WhoseClassHoldsState_IsAStartupError_NamingTheTextToWrite`|
|The editor reports an object that `AddSingleton` cannot take, and none that it can|`ServiceRegistrationTests.AnObjectGivenToAddSingleton_IsReported_WhenItsClassHoldsState_OrIsNotTheService`|
|The editor reports a registration that provides nothing, at the argument that is wrong, and none that may provide its service|`ServiceRegistrationTests.ARegistrationThatProvidesNoService_IsAWarning_AtItsSecondArgument_ThatNamesWhatIsWrong`, `ServiceRegistrationTests.AServiceNamedByItsClass_IsReportedAtTheFirstArgument_WithTheTextToWrite`, `ServiceRegistrationTests.ARegistrationThatMayProvideItsService_IsNotReported`|
|What `ResponseOf` returns is the response|`RDWebHostDispatchTests.WhatResponseOfReturns_IsTheResponse`|
|A `Sub` that returns no result answers `204`|`RDWebHostDispatchTests.ASubsValueThatIsNoResult_IsAnswered204`|
|A program with no entry point, service or factory is served as each procedure's run alone|`RDWebHostDispatchTests.AProgramWithNoEntryPointServiceOrFactory_IsServedAsEachProceduresRunAlone`|
|A `Program.Run` that does not complete is a startup error, and the pool makes no machine|`RDWebHostDispatchTests.AProgramRunThatDoesNotComplete_IsAStartupError_AndThePoolMakesNoMachine`|
|A parameter declared `As RDWeb.Configuration` is given the host's configuration: a service's, a singleton's too, a filter's, a factory's and an action's|`RDWebHostConfigurationTests.EachParameterRDWebGivesByItsType_IsGivenTheConfiguration_FromOneCallOfTheRun`, `RDWebHostConfigurationTests.EachRequestOfAMachine_IsGivenTheConfiguration`|
|Neither the query string nor the body binds an action's `Configuration` parameter|`RDWebHostConfigurationTests.AnActionsConfiguration_IsBoundFromNeitherTheQueryNorTheBody`|
|`Configuration` alone is the library's class unless the program has a module of that name|`RDWebHostConfigurationTests.AParameterAsConfiguration_IsTheLibrarys_UnlessItNamesATypeOfTheProgram`|
|`Configuration` or `RequestContext` alone is not the library's class when the parameter's module has an `Enum` or a `Type` of that name|`RDWebEndpointReaderTests.AParameterOfATypeTheModuleDeclares_NamedAsTheLibrarys_IsTheBodys_AndOneOfAnotherModuleIsNot`|
|The configuration holds what `Program.Run`'s builder is given, as the host started; a key with no value is `Empty`|`RDWebHostConfigurationTests.TheConfiguration_HasWhatProgramRunsBuilderHas_AsTheHostStarted`, `RDWebCallProviderTests.TheHostsConfiguration_IsTheFactorys_OneObjectOfTheSession_AndIsEmptyForAKeyItHasNot`|
|RDWeb writes no setting's value to a request's answer or its log lines, to the OpenAPI document, or to the startup error of a `Program.Run` that fails|`RDWebHostConfigurationTests.RDWeb_WritesNoSettingsValue_InAnAnswer_ALogLine_OrTheOpenApiDocument`, `RDWebHostConfigurationTests.AProgramRunThatFails_IsAStartupErrorWithNoSettingsValue_ThoughTheErrorsVerboseTextHasIt`|
|A program the dispatch cannot serve is a startup error that names why|`RDWebHostDispatchTests.AProgramTheDispatchCannotServe_IsAStartupError_NamingWhy`|
|A request hook's result is the response, and its `Nothing` lets the action run; an error hook's result answers the action's run-time error|`RDWebHooksControllerTests.ARequestHookThatGivesAResult_IsTheResponse`, `RDWebHooksControllerTests.ARequestHookThatGivesNothing_LetsTheActionAnswer`, `RDWebHooksControllerTests.AnErrorHook_AnswersTheActionsRunTimeError`, `RDWebHostedControllerTests.ARequestHookThatGivesAResult_IsTheResponse_AndTheActionDoesNotRun`, `RDWebHostedControllerTests.AnErrorHook_AnswersTheActionsRunTimeError_WithItsNumberAndTheRequestsPath`|
|The context has the request's method, path, headers by name in any case, and user, which is one object|`RDWebCallProviderTests.TheContext_HasTheRequestsMethodPath_AndHeadersByNameInAnyCase`, `RDWebCallProviderTests.TheUser_HasTheClaimsTheHostGave_AndIsOneObject`, `RDWebCallProviderTests.ARequestWithNoUser_IsNotAuthenticated_AndHasNoClaim`|
|A request's run-time error that nothing answered is answered by the exception handler, in a run of its own on a machine of the pool, given the request, the number and the description|`RDWebExceptionHandlerTests.AnErrorNothingAnswered_IsAnsweredByTheFunction_GivenTheRequestTheNumberAndTheDescription`|
|Any other outcome, a refused argument, and a request the visitor left, do not ask the exception handler|`RDWebExceptionHandlerTests.WhateverIsNotAnUnansweredError_DoesNotAskTheFunction`, `RDWebExceptionHandlerTests.ARequestTheClientLeft_DoesNotAskTheFunction`|
|An exception handler that returns `Nothing` or fails leaves the first error's `500`, and is asked once|`RDWebExceptionHandlerTests.AFunctionThatGivesNoAnswer_LeavesTheErrorsOwn500_AndIsAskedOnce`|
|Each error the exception handler is asked about is logged once, with its number and no text of the error or the request|`RDWebExceptionHandlerTests.EachError_IsLoggedOnce_WithItsNumber_AndNoneOfItsText`, `RDWebExceptionHandlerTests.AProgramThatNamesNoFunction_AnswersAsItDid_AndLogsAsItDid`|
|A composed program's exception handler answers the errors of its action, filter, service, `Class_Initialize`, returned value and `OnError`|`RDWebExceptionHandlerIntegrationTests.AnErrorNothingAnswered_IsAnsweredByTheProgramsFunction_GivenItsNumber`, `RDWebExceptionHandlerIntegrationTests.AFunctionThatGivesNoAnswer_LeavesTheErrorsOwn500`|
|A visitor who leaves while the exception handler runs has the error logged as when the program names none|`RDWebExceptionHandlerTests.ARequestTheClientLeftWhileTheFunctionRan_IsLoggedAsWithoutAFunction`|
|The builder records one exception handler; an empty name or a second one is error 5|`RDWebCallProviderTests.AnExceptionHandler_IsRecorded_AndAnEmptyNameOrASecondOne_IsError5`|
|The builder records services, schemes, policies and filters in order, and reads the configuration by key in any case|`RDWebCallProviderTests.ServicesSchemesPoliciesAndFilters_AreRecorded_EachInTheOrderItWasAdded`, `RDWebCallProviderTests.TheConfiguration_ReadsAKeyInAnyCase_AndIsEmptyForAKeyItHasNot`|
|A registration takes two arguments, and nothing is asked of a class's default instance|`RDWebCallProviderTests.ARegistration_RequiresItsTwoArguments_EachAVariantByValue`, `RDWebCallProviderTests.AServiceMadeByAClass_IsRecordedByIt_WithNothingAskedOfItsObject`|
|A service named by an object raises error 5, whose description names the text to write, and is not recorded|`RDWebCallProviderTests.AServiceNamedByAnObject_IsError5_WhoseDescriptionNamesTheTextToWrite_AndIsNotRecorded`|
|A scoped or transient service given an object that is not its class's default instance raises error 5 and is not recorded|`RDWebCallProviderTests.AServiceGivenAnObjectThatIsNotItsClassesDefaultInstance_IsError5_AndIsNotRecorded`|
|A singleton given an object, a default instance or a new one, is recorded as an instance of its class|`RDWebCallProviderTests.ASingletonGivenAnObject_IsRecordedAsAnInstanceOfItsClass`|
|A service's argument that is neither raises the error of its coercion to a `String`|`RDWebCallProviderTests.AServiceArgumentThatIsNoClassAndNoText_IsItsCoercionsError`|
|A service, a policy, a filter or a scheme the builder cannot record raises error 5, whose description says what is wrong|`RDWebCallProviderTests.ARegistrationTheLibraryRefuses_IsError5_WhoseDescriptionSaysWhich`|
|A member an object of the library does not have raises error 438|`RDWebCallProviderTests.AMemberAnObjectDoesNotHave_IsError438`|
|A result's body is held for the result, and a response's for the response, and goes with it|`RDWebCallProviderTests.AnObjectABodyIs_IsHeldForTheResult_AndForItsResponse`|
|A valid token reaches the action; RD-VBA reads only its scheme's claims, and every role|`RDWebAuthenticationTests.AValidToken_ReachesTheAction_AndRDVBAReadsOnlyTheAllowListedClaims_AndEveryRole`|
|A policy's scheme authenticates its requests, with no default scheme|`RDWebAuthenticationTests.APolicysScheme_AuthenticatesItsRequests_ThoughThereIsNoDefaultScheme`|
|A request to a kept machine's controller is given its own caller's user|`RDWebAuthenticationTests.AKeptControllersRequest_IsGivenItsOwnCallersUser_AndNoOneElses`|
|`X-Forwarded-Proto` is believed from loopback and the known proxies only|`RDWebAuthenticationTests.ForwardedProto_IsBelieved_FromLoopbackAndTheKnownProxiesOnly`|
|Each startup error of authentication names why, and serves nothing|`RDWebAuthenticationTests.EachStartupError_NamesWhy_AndNoRequestIsServed`|
|Without a valid token, an authorized endpoint answers `401` and runs nothing|`RDWebAuthenticationTests.AnAuthorizedEndpoint_Answers401_WithoutAValidToken_AndRunsNothing`|
|A policy's role and claim are read from the token; a user who fails it is answered `403`|`RDWebAuthenticationTests.APolicysRole_IsTheTokensRoles`, `RDWebAuthenticationTests.APolicysClaim_IsReadFromTheToken_NotFromTheAllowList`|
|`'@AllowAnonymous` lifts the controller's `'@Authorize` for its action only|`RDWebAuthenticationTests.AllowAnonymous_LiftsTheControllersAuthorize_ForItsActionOnly`|
|`'@Authorize` and `'@AllowAnonymous` answer as `[Authorize]` and `[AllowAnonymous]` do|`RDWebAuthorizeParityTests.ARequestToAnAuthorizedAction_IsAnsweredAsAspNetCoresAuthorizeAnswersIt`, `RDWebAuthorizeParityTests.APolicyNameOfSpaces_IsTheDefaultPolicy_AsForAspNetCore`|
|With two schemes, a policy with no scheme and a bare `'@Authorize` join the named one|`RDWebAuthorizeParityTests.WithTwoSchemes_APolicyWithNoSchemeAndABareAuthorize_JoinTheNamedOne_AsForAspNetCore`, `RDWebAuthorizeParityTests.WithTwoSchemes_TwoPoliciesOfTwoSchemes_AreAnsweredAsAspNetCoreAnswersThem`|
|An anonymous action under `'@Authorize` is served, and knows its user|`RDWebAuthorizeParityTests.WithTwoSchemes_AnAllowAnonymousAction_UnderABareAuthorize_IsServed_AsAspNetCoreServesIt`, `RDWebAuthorizeParityTests.AnAllowAnonymousAction_UnderAPolicyOfAScheme_KnowsItsUser_AsAspNetCoresDoes`|
|Mapped without the host, the application's own policies apply, and one without `UseAuthorization` runs nothing|`RDWebAuthorizeParityTests.MappedIntoAnotherApplication_AuthorizeUsesItsOwnPolicies`, `RDWebAuthorizeParityTests.MappedIntoAnApplicationWithoutAuthorization_AnAuthorizedEndpointRunsNothing`|
|A kept controller with `'@Authorize` asks every request for its user, before a program is made or reached|`RDWebAuthenticationTests.AKeptControllerWithAuthorize_AsksEveryRequestForItsUser_BeforeAProgramIsMadeOrReached`|
|The controller's `'@Authorize` and the action's policy both apply|`RDWebAuthenticationTests.TheControllersAuthorize_AndTheActionsPolicy_BothApply`|
|An annotation the host reads whose arguments do not match its declaration stops the host, naming where and how|`RDWebAuthenticationTests.AnAnnotationWhoseArgumentsDoNotMatchItsDeclaration_IsAStartupError_NamingWhereAndHow`|
|A `Partial` module stops the host, naming its file without its folder|`RDWebEndpointReaderTests.APartialModule_IsAStartupError_NamingItsFileAndTheModule`|
|`'@Authorize Admins` and `'@Authorize("Admins", "Editors")` each require the Admins policy alone|`RDWebAuthenticationTests.AnAuthorizeWrittenAsAName_OrWithMoreArguments_RequiresItsOnePolicy`|
|An address finds its page, with no redirect|`RDWebStaticPagesTests.AnAddress_FindsItsPage_WithNoRedirect`, `RDWebStaticPagesTests.APageAndAFolder_OfOneName`, `RDWebStaticPagesTests.TheExactFile_WinsOverItsPage`|
|A page wins over a `GET` route, and a `POST` reaches its action|`RDWebStaticPagesTests.APage_HidesAGetRoute_AndLeavesThePostToItsAction`|
|An address that matches nothing is a `404`, with the page or problem details|`RDWebStaticPagesTests.AnUnmatchedAddress_Is404_WithThePageOrProblemDetails`, `RDWebStaticPagesTests.ASiteWithNo404Page_AnswersABrowserAnEmpty404`|
|What a route answers is not replaced|`RDWebStaticPagesTests.WhatARouteAnswers_IsNotReplaced`|
|A file of the immutable folder is kept for a year, and any other is asked for again|`RDWebStaticPagesTests.AFileOfTheImmutableFolder_IsKeptForAYear_AndAnyOther_IsAskedAgain`|
|Without the keys, files are served as ASP.NET Core serves them|`RDWebStaticPagesTests.WithNoKey_NothingChanges`|
|Every answer has the site's headers, and a header the host sets wins|`RDWebResponseHeadersTests.EveryAnswer_HasTheHeaders`, `RDWebResponseHeadersTests.WhatTheCodeSets_Wins`|
|A later source replaces a header, and an empty value removes it|`RDWebResponseHeadersTests.ALaterSource_ReplacesAHeader_InAnyCase_AndAnEmptyValueRemovesIt`|
|A header that cannot be sent, or an immutable folder that is the web root, stops the host|`RDWebResponseHeadersTests.EachWrongHeader_IsAStartupError_ThatDoesNotShowItsValue`, `RDWebResponseHeadersTests.HeadersWrittenAsOneText_OrAsAList_AreAStartupError`, `RDWebStaticPagesTests.AnImmutableFolderThatIsTheRoot_IsAStartupError`|
