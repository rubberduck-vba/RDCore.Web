# RDCore.Web
<sup>_Ce document est disponible en [français](./README.fr.md)_</sup>

![VIVAT CUCUMIS](./assets/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

## Overview

This repository is for **RDCore.Web**, the web framework of [RDCore](https://github.com/rubberduck-vba/RDCore). RDCore.Web serves the class modules of an RD-VBA project through ASP.NET Core. Rubberduck annotations such as `'@Controller`, `'@HttpGet` and `'@HttpPost` describe the endpoints, and the frontend can be any Node.js app.

The RD-VBA language model comes from the [RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK) package. The documentation is on the [RDCore.Web site](https://rubberduck-vba.github.io/RDCore.Web/).

[![Build and Test](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml/badge.svg)](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml)
[![Coverage](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/rubberduck-vba/RDCore.Web/badges/coverage.json)](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml)

### Status

RDCore.Web maps the endpoints of an application and serves them through ASP.NET Core. It reads the endpoints from the annotations in a module's source, and its host runs the program that `rdc compose` composes from a project: each machine is an RDCore runtime session of that program.

| Part | Status |
|---|---|
| Endpoints from the `'@Controller` annotation and those of the HTTP methods, `'@HttpGet`, `'@HttpPost`, `'@HttpPut`, `'@HttpPatch`, `'@HttpDelete`, `'@HttpHead` and `'@HttpOptions`: the HTTP method, the route under the controller's, and a check that each route parameter names a parameter of the procedure | Works, from each annotation's name and argument. |
| The machine pool: each request runs alone on one machine, and a request that finds no idle machine waits for one without holding a thread | Works. The pool grows from its minimum to its maximum, resets each machine after each request, and recycles a machine after a set number of requests or one that did not end. A request past its deadline is canceled, and a machine that does not stop is replaced. A pool of one machine serves its requests one at a time. |
| Binding: a route value or a query string value into the procedure's parameter of that name, as a string; the JSON body of a `POST`, a `PUT` or a `PATCH` into the parameter `'@FromBody` names, else the first parameter its route does not bind, and of a `DELETE` into the parameter `'@FromBody` names only | Works. |
| Diagnostics of the body binding: [RDW00001](docs/diagnostics/rdw00001.md) where no `'@FromBody` names the body's parameter, with a quick fix that adds it, and [RDW00002](docs/diagnostics/rdw00002.md) at each further parameter of an action that takes a body, that its route does not bind | Works, in an RDCore platform that loads the RDWeb extension. |
| A diagnostic of the objects of a class that an action takes or returns: [RDW00003](docs/diagnostics/rdw00003.md) at the body's parameter or the action's name, naming each member that does not come back as it went out through JSON | Works, in an RDCore platform that loads the RDWeb extension. |
| Responses: the procedure's value as JSON (`200`), no value (`204`), a run-time error as `500` with a problem details body (RFC 9457) that holds the error's number and code, and the [results](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.5.0.responses.html#54-results) of `RDWeb.Results`, such as `Status(404, "No order 7.")`, with [RDW00007](docs/diagnostics/rdw00007.md) at a literal code that is not an HTTP status code | Works. A project references the `RDWeb` library, and so `RDWeb.Results`, when it is in RDCore.Web's library workspace (`library/.rdworkspace`). |
| The host: the program of a composition (`--RDWeb:Composition`), its endpoints served by a pool and by kept machines, the files of its web root, and the external host of its own machines | Works. The procedure of a class module runs, for each request, on a new instance of the class, or on the object its factory returns when the class has a default instance. |
| The [OpenAPI document](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.9.0.openapi.html) of the endpoints, at `/openapi/v1.json`: an operation for each endpoint, with the JSON Schemas of its parameters, its body and its value, and its Swagger UI page at `/swagger` | Works. Served by default in the Development environment, in which `dotnet run` starts the host; `--RDWeb:OpenApi true` or `false` decides it in any other. |

The annotations of a controller module:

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

`Hello` is the endpoint `GET /api/hello/{name}`, and its route binds `name`. The host serves it from the composition of its project ([Hosting](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.7.0.hosting.html#72-the-rdcoreweb-host)).

## Installation

The latest release is [v0.1.0-alpha](https://github.com/rubberduck-vba/RDCore.Web/releases/tag/v0.1.0-alpha), an alpha prerelease. It attaches no files: RDCore.Web builds from its source at that tag ([Building from source](#building-from-source)). From the repository root, `PublishExtension.ps1` builds the host and publishes it into an RDCore platform as the RDWeb extension:

```
./PublishExtension.ps1 -PlatformRoot <platform folder>
```

## The solution

| Project | What it is |
|---|---|
| `RDCore.Web` | The framework library, and the repository's NuGet package. It builds on RDCore.SDK and ASP.NET Core. |
| `RDCore.Web.Host` | The ASP.NET Core host that serves an application. Started by an RDCore platform, it is the RDWeb extension, which reports the `RDW` diagnostics; `PublishExtension.ps1` publishes it into a platform's `Extensions/RDCore.Web/` folder. |
| `RDCore.Web.Tests` | The tests (MSTest). |

## Building from source

With the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), from the repository root:

```powershell
dotnet build RDCore.Web.slnx
dotnet test RDCore.Web.slnx
```

The RDCore.SDK package comes from nuget.org, at the version that `Directory.Build.props` sets (`RDCoreSdkVersion`). A build on a package that is not published passes its version and its feed, as `-p:RDCoreSdkVersion` and `-p:RestoreConfigFile`.

## Documentation

- [Overview](https://rubberduck-vba.github.io/RDCore.Web/overview.html)
- [Getting started](https://rubberduck-vba.github.io/RDCore.Web/getting-started.html)
- [Reference](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.html)
- [Diagnostics](https://rubberduck-vba.github.io/RDCore.Web/diagnostics/)
- [API](https://rubberduck-vba.github.io/RDCore.Web/api/)

## See also

- [The RDCore.Web documentation](https://rubberduck-vba.github.io/RDCore.Web/)
- [RDCore](https://github.com/rubberduck-vba/RDCore): the platform, its runtime and its language server
- [RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK): the language model and platform plumbing that every RDCore component and extension builds on
- [RDCore.VSCode](https://github.com/rubberduck-vba/RDCore.VSCode): the Visual Studio Code extension
- [Code of Conduct](https://github.com/rubberduck-vba/RDCore/blob/main/CODE_OF_CONDUCT.md)
- [Contributing](https://github.com/rubberduck-vba/RDCore/blob/main/CONTRIBUTING.md): open to individuals under the [RDCore CLA](https://github.com/rubberduck-vba/RDCore/blob/main/CLA.md), one signature for every RDCore repository; corporate contributions are planned

> [!IMPORTANT]
> **License:** RDCore.Web is licensed under the GNU General Public License, version 3 or any later version ([LICENSE-GPLv3.md](LICENSE-GPLv3.md)). The license file reproduces the official text, in English. A French version of the license is available on request. What you build with RDCore.Web is yours: [NOTICE.md](NOTICE.md) covers the applications built with RDCore.Web and the RDCore.SDK package.

<hr/>
<p align='center'><img alt='Logo™ 9562-7303 Québec inc.' src='./assets/vector-ducky.svg' style='width:200px; align:center;' /></p>
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center' style='font-size:8pt;'>
<small>© Copyright <strong>9562-7303 Québec inc.</strong> (2026)<br/><em>Seul, &quot;Rubberduck&quot; est utilisé pour fins de référence au projet open-source legacy <strong>utilisé publiquement ainsi depuis 2015</strong> et sans lien ni affiliation avec tout tiers détenteur d'une marque semblable dans quelque juridiction que ce soit.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; et &quot;VIVAT CUCUMIS&quot; sont des marques de commerce revendiquées par 9562-7303 Québec inc. (en attente); Toutes les marques appartiennent à leur détenteur respectif.<br/>RDCore.Web n'est pas un produit de Microsoft et n'est pas affilié à Microsoft, ni directement, ni indirectement.</em><br/><br/><em>If used alone, &quot;Rubberduck&quot; is used as a reference to the legacy open-source project <strong>the same way it has been used publicly since 2015</strong> and without any links or affiliation with any third-party trademark holders of a similar trademark in any jurisdiction.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; and &quot;VIVAT CUCUMIS&quot; are trademarks claimed by 9562-7303 Québec inc. (pending). All trademarks belong to their respective owners.<br/>RDCore.Web is not a Microsoft product and is not affiliated with Microsoft, directly or indirectly.</em></small>
</p>
