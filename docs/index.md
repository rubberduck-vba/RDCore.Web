# RDCore.Web
<sup>_Ce document est disponible en [français](index.fr.md)_</sup>

![VIVAT CUCUMIS](images/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

> [!NOTE]
> RDCore.Web is an alpha prerelease ([v0.6.0-alpha](https://github.com/rubberduck-vba/RDCore.Web/releases/tag/v0.6.0-alpha)). Its host serves the endpoints of a composed program: see [What works](#what-works).

---
## What it is

**RDCore.Web** is the web framework of [RDCore](https://rubberduck-vba.github.io/RDCore/). It serves the procedures of an RD-VBA project's modules as HTTP endpoints, through ASP.NET Core. Rubberduck comment annotations declare them: `'@Controller` on the module, `'@HttpGet` and `'@HttpPost` on its procedures. A procedure's arguments and value pass as JSON, so the frontend can be any app that sends HTTP requests, such as a Node.js or React app.

```vb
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

`Hello` is the endpoint `GET /api/hello/{name}`. The annotations are comments to VBA, so the module compiles in VBA as it is.

---
## What works

|Part|Status|
|---|---|
|Endpoints from `'@Controller` and the HTTP method annotations: `'@HttpGet`, `'@HttpPost`, `'@HttpPut`, `'@HttpPatch`, `'@HttpDelete`, `'@HttpHead` and `'@HttpOptions`, each with the route under the controller's|Works: read from a module's parse.|
|Binding: route values and query string values into the parameters of their names; the JSON body of a `POST`, a `PUT` or a `PATCH` into the parameter `'@FromBody` names, else the first one its route does not bind, and of a `DELETE` into the parameter `'@FromBody` names only|Works.|
|Responses: the procedure's value as JSON (`200`), no value (`204`), a value that does not fit its parameter as `400`, a run-time error as `500`, each with problem details, and the [results](specs/rdweb.5.0.responses.md#54-results) of `RDWeb.Results`, such as `Status(404, "No order 7.")`|Works.|
|A pool of machines, each running one request at a time: it grows to its maximum, resets each machine after each request, and recycles a machine after a set number of requests|Works.|
|Kept machines: a machine for each key of a controller with `'@KeptMachine`, made by `'@NewMachine` and never reset between its requests|Works.|
|Services and startup: `Program.Run`, `'@Service` classes, the factories of controllers with a default instance, filters, and one function for the errors of every controller|Works.|
|JSON values: objects of the workspace's classes, typed arrays and `Collection`, and the `RDJson` library for VBA code|Works, in an endpoint's arguments and value, and in VBA code.|
|Databases: constant SQL on a PostgreSQL database of the host's configuration, its values given by `@Name`, through [`RDWeb.Databases`](specs/rdweb.11.0.databases.md)|Works.|
|The [OpenAPI document](specs/rdweb.9.0.openapi.md) at `/openapi/v1.json`, and its Swagger UI page at `/swagger`|Works, by default in the Development environment.|
|The `RDW` [diagnostics](diagnostics/rdw00001.md), each with its page|Works in an RDCore platform that loads the RDWeb extension.|
|The host: the program of a composition (`--RDWeb:Composition`), its endpoints, the files of its web root, and the external host of its own machines|Works.|
|A public site: HTML pages at clean addresses, your own `404` page, long caching for a folder of the web root ([static files](specs/rdweb.7.0.hosting.md#75-static-files)), and your own [response headers](specs/rdweb.7.0.hosting.md#76-response-headers)|Works, when the host's configuration asks for them.|

---
## Where to go next

|Page|Read it to|
|---|---|
|[Overview](overview.md)|See how an annotated class module becomes endpoints, and how RDCore.Web relates to ASP.NET Core and to an Excel or Access project.|
|[Getting Started](getting-started.md)|Build and run the host, write a controller module and call it.|
|[Reference](specs/rdweb.md)|Look up each part's syntax and rules (English only).|
|[Diagnostics](diagnostics/rdw00001.md)|Look up each `RDW` diagnostic.|
|[API](xref:RDCore.Web.Endpoints)|Look up the .NET types that implement them (English only).|
|[RDCore.Web repository](https://github.com/rubberduck-vba/RDCore.Web)|Read the source and how to build it.|

---
[ACCUEIL](index.fr.md) • HOME | [APERÇU](overview.fr.md) • [OVERVIEW](overview.md) | [DÉMARRER](getting-started.fr.md) • [GET STARTED](getting-started.md) | [RDCore](https://rubberduck-vba.github.io/RDCore/) | [SDK](https://rubberduck-vba.github.io/RDCore.SDK/api/RDCore.SDK.html) | 🌐 [rubberduckvba.ca](https://rubberduckvba.ca)

---
