# Getting Started
<sup>_Ce document est disponible en [français](getting-started.fr.md)_</sup>

This page builds and runs the RDCore.Web host, writes a controller module, composes it into a program, calls it, and gives a controller its services. It
assumes a command line, [Git](https://git-scm.com/), the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), and `rdc`, the RDCore command
line, built from the [RDCore](https://github.com/rubberduck-vba/RDCore) repository. It assumes no ASP.NET Core: the [Overview](overview.md) says how RDCore.Web uses it.

---
## 1. Build and test

```powershell
git clone https://github.com/rubberduck-vba/RDCore.Web.git
cd RDCore.Web
dotnet build RDCore.Web.slnx
dotnet test RDCore.Web.slnx
```

|Project|What it is|
|---|---|
|`RDCore.Web`|The framework library.|
|`RDCore.Web.Host`|The ASP.NET Core application that serves an application's endpoints and pages.|
|`RDCore.Web.Tests`|The tests.|

---
## 2. Run the host

```powershell
dotnet run --project RDCore.Web.Host
```

The host writes the address it listens on, `http://localhost:5000` by default; [Kestrel](https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel)
explains how to change it. Open that address in a browser: the host serves `index.html` from its `wwwroot` folder, a page with a **Name** box and a
**Call** button. Without a program, the host serves its page only. With
`RDWeb:StaticFiles:HtmlPages` set to `true`, a page `about.html` is at `/about` ([Static Files](specs/rdweb.7.0.hosting.md#75-static-files)).
Press Ctrl+C to stop the host.

`RDWebHostApplicationTests.TheRoot_ServesThePage_WhichLoadsItsScript` pins the page.

---
## 3. Write a controller module

The page calls this endpoint, `GET /api/hello/{name}`. In a new folder, `Hello`, save this class module as `Greetings.cls`:

```vb
VERSION 1.0 CLASS
BEGIN
  MultiUse = -1  'True
END
Attribute VB_Name = "Greetings"
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = False
Attribute VB_Exposed = False
'@Controller("api")
Option Explicit

'@HttpGet("hello/{name}")
Public Function Hello(ByVal name As Variant) As Variant
    Dim greeting As Object
    Set greeting = CreateObject("Scripting.Dictionary")
    greeting.Add "greeting", "Hello, " & name & "!"
    Set Hello = greeting
End Function
```

|Line|What it declares|
|---|---|
|`'@Controller("api")`|The class module is a controller. Its route, `api`, prefixes the routes of its endpoints. It goes in the module's declarations section.|
|`'@HttpGet("hello/{name}")`|`Hello` serves `GET` requests on `api/hello/{name}`. It goes on the line above the procedure.|
|`{name}`|A route parameter: it binds the procedure's `name` parameter, as a string.|

A route parameter that names no parameter of the procedure is an error. The
[RDCore.Web Reference](specs/rdweb.md) has the rules of each annotation.

`RDWebEndpointTests.AnHttpGetAnnotation_ServesTheProcedureForGet_OnTheControllersRouteAndItsOwn` and
`RDWebEndpointsHostingTests.TheRouteValues_BindTheirParameters_AsStrings` pin the endpoint and its binding.

---
## 4. Compose the program

From the `Hello` folder:

```powershell
rdc new .
rdc compose .
```

`rdc new` writes the project file, `.rdproj`, with the folder's modules. `rdc compose` writes the program to `bin/Debug/Hello.rdcomposition`.

---
## 5. Run the host with the program

From the `RDCore.Web` folder, with the full path of the composition:

```powershell
dotnet run --project RDCore.Web.Host -- --RDWeb:Composition C:\path\to\Hello\bin\Debug\Hello.rdcomposition
```

The path is a full one because `dotnet run` starts the host in its project folder, and a relative path is read from there. The host loads the program and
maps the endpoints of its controllers before it serves any request. [§7.2 The RDCore.Web Host](specs/rdweb.7.0.hosting.md#72-the-rdcoreweb-host) lists
its other options.

A program reads the environment variables of the host's process with `Environ`, unless the execution policy of the platform that composed it forbids it
([Execution Policy](specs/rdweb.7.0.hosting.md#execution-policy)).

`RDWebHostApplicationTests.AComposition_IsLoadedFromItsFullPath_WithTheHostAsItsMachinesExternalHost_AndItsControllersEndpointsAreServed` pins the
loading and the endpoints.

---
## 6. Call it

Type a name on the page and select **Call**, or send the request from a command line:

```powershell
curl.exe -i http://localhost:5000/api/hello/World
```

```
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"greeting":"Hello, World!"}
```

The procedure's arguments and value pass as JSON: the `Dictionary` it returns is the response's JSON object. The request runs on a machine of the host's
pool, on a new instance of `Greetings`. `RDWebEndpointsHostingTests.TheValueAProcedureReturns_IsTheJsonBodyOfTheResponse` pins that response.

---
## 7. Describe it

The host serves an OpenAPI document of its endpoints:

```powershell
curl.exe http://localhost:5000/openapi/v1.json
```

Its operation `Greetings_Hello` is `GET /api/hello/{name}`, with the JSON Schemas of the procedure's parameter and value. A client generator reads it:
[§9.3 A TypeScript Client](specs/rdweb.9.0.openapi.md#93-a-typescript-client) makes a typed `fetch` client from it.
`RDWebHostApplicationTests.TheOpenApiDocument_IsServed_WithTheProgramsSchemas` pins the document.

Open <http://localhost:5000/swagger> in a browser: the page lists the operation, and **Try it out** calls it with the `name` typed there. The host
serves the document and the page in the Development environment, which its launch settings give `dotnet run`; a host started otherwise serves them with
`--RDWeb:OpenApi true`.

---
## 8. Give a controller its services

`Greetings` needs only its argument. A controller that needs a price list or a clock is given it as a service, as ASP.NET Core does with
[dependency injection](https://learn.microsoft.com/aspnet/core/fundamentals/dependency-injection). The sample
[`RDWebServices`](https://github.com/rubberduck-vba/RDCore.Web/tree/main/RDCore.Web.Tests/Samples/RDWebServices) answers what an order would cost. Its
standard module `Program` registers its services.

The short form of a registration names the interface and the class:

```vb
    builder.Services.AddScoped IPriceList, ShopPrices
    builder.Services.AddScoped IQuoteCalculator, QuoteCalculator
```

RDWeb calls the class's own `Create`, and gives it the services its parameters name; a class with no `Create` is made with `New`. The interface and the
class both have `VB_PredeclaredId = True`, which makes their names values. Under `Option Explicit`, a mistyped name is a compile error. RDWeb takes the
class only: where ASP.NET Core's `AddSingleton` also takes an object, RDWeb refuses one such as `New ShopPrices`, so what a service needs goes in its
`Create`.

The sample registers each service with two strings, which name a function that makes it:

```vb
Public Sub Run(ByVal builder As RDWeb.WebApplicationBuilder)
    ' the type a parameter asks for, then the function that makes one.
    builder.Services.AddScoped "IPriceList", "Factories.PriceList"
    builder.Services.AddScoped "IQuoteNotes", "Factories.RequestNotes"
    builder.Services.AddScoped "IQuoteCalculator", "Factories.Calculator"
End Sub
```

The first string is a type, an interface or a class of the project. The second is a public function of a standard module that returns one. A service that
needs others declares them as the parameters of its function:

```vb
Public Function Calculator(ByVal prices As IPriceList, ByVal notes As IQuoteNotes) As IQuoteCalculator
    Set Calculator = QuoteCalculator.Create(prices, notes)
End Function
```

A controller declares them as the parameters of its `Create`, which makes the controller of each request:

```vb
Public Function Create(ByVal calculator As IQuoteCalculator, ByVal notes As IQuoteNotes) As QuotesController
    Dim made As QuotesController
    Set made = New QuotesController
    made.Inject calculator, notes
    Set Create = made
End Function
```

For a request, RDWeb makes the price list and the notes, then the calculator, then the controller. `Create` runs on the class's default instance, so
the class has `VB_PredeclaredId = True`.

|RDCore.Web|ASP.NET Core|
|---|---|
|`Program.Run`, given the `builder`|`Program.cs`, after `WebApplication.CreateBuilder(args)`|
|`AddScoped IPriceList, ShopPrices`|`AddScoped<IPriceList, ShopPrices>()`|
|`AddScoped "IPriceList", "Factories.PriceList"`|`AddScoped<IPriceList>(services => new ShopPrices())`|
|A controller's `Create`|A controller's constructor|
|`Run` returns|`app.Run()`|

There is no `app.Run()` to call. The host runs `Program.Run` once, when it starts, and serves requests once `Run` returns. If `Run` ends in an error, or
a parameter asks for a service that is not registered, the host stops and says why.

### Read a setting

A service's function, a controller's `Create`, a filter or an action that declares a parameter `As RDWeb.Configuration` is given every setting of the host, as
ASP.NET Core gives an `IConfiguration`. Nothing registers it:

```vb
Public Function Mailer(ByVal settings As RDWeb.Configuration) As IMailer
    Set Mailer = SmtpMailer.Create(settings.Item("Mail:Host"))
End Function
```

`Mail:Host` is `Host` in the `Mail` section of `appsettings.json`, or the environment variable `Mail__Host`. `Program.Run` reads the same settings with
`builder.Configuration`. A setting that has no value is `Empty`. The host reads its settings when it starts, so restart it to change one.

### Start it

The project references the `RDWeb` library by name, in the `References` of its `.rdproj`. The `rdc` that composes it is that of a platform that has the
RDWeb extension, which `PublishExtension.ps1` publishes. From the `RDCore.Web` folder:

```powershell
rdc compose RDCore.Web.Tests/Samples/RDWebServices
dotnet run --project RDCore.Web.Host -- --RDWeb:Composition C:\path\to\RDCore.Web\RDCore.Web.Tests\Samples\RDWebServices\bin\Debug\RDWebServices.rdcomposition
curl.exe http://localhost:5000/api/quotes/duck/12
```

```
{"Item":"duck","Quantity":12,"Total":27,"Notes":["10% off for a dozen or more."]}
```

F5 and `rdc run` do not start a web project. They start a program at a procedure that takes no argument, or only a `ParamArray`, and `Program.Run`
takes the host's builder: `rdc run` answers [RDC30001](https://rubberduck-vba.github.io/RDCore/diagnostics/rdc30001.html), no entry point. The host starts it, as above.

### How long a service lasts

|Registered with|A new object is made|
|---|---|
|`AddScoped`|For each request. Everything the request makes is given the same one: the calculator adds a note, and the controller reads it.|
|`AddTransient`|For each parameter that needs it.|
|`AddSingleton`|For each machine. A machine of the pool lets go of it after each request, so there it lasts one request, as a scoped service does. It outlives the request only on a [kept machine](specs/rdweb.6.0.machines.md#62-kept-machines).|

An ASP.NET Core singleton is one object for the whole application. In RDCore.Web, a counter or a cache in a singleton is empty again at the pool's next
request. Keep what must last outside the program, or on a kept machine.
[§7.3 The Request Dispatch](specs/rdweb.7.0.hosting.md#73-the-request-dispatch) has the rules.

`RDWebServicesIntegrationTests.AControllersCreate_IsGivenTheServicesProgramRunRegisters_EachMadeWithTheServicesItNeeds`,
`RDWebServicesIntegrationTests.TheNextRequestOfAMachine_IsGivenTheSameObject_OnlyOfASingleton_OnAKeptMachine` and
`RDWebHostDispatchTests.AServiceTwoParametersTake_IsMadeOnce_WhenScoped_AndOnceForEach_WhenTransient` pin the services and how long they last.

---
## Next

- [Overview](overview.md): how the parts fit together, and how they relate to ASP.NET Core.
- [RDCore.Web Reference](specs/rdweb.md): each part's syntax and rules (English only).
- [API reference](xref:RDCore.Web.Endpoints): the .NET types (English only).

---
[ACCUEIL](index.fr.md) • [HOME](index.md) | [APERÇU](overview.fr.md) • [OVERVIEW](overview.md) | [DÉMARRER](getting-started.fr.md) • GET STARTED | [RDCore](https://rubberduck-vba.github.io/RDCore/) | [SDK](https://rubberduck-vba.github.io/RDCore.SDK/api/RDCore.SDK.html) | 🌐 [rubberduckvba.ca](https://rubberduckvba.ca)

---
