# RDCore.Web
<sup>_This document is available in [English](./README.md)_</sup>

![VIVAT CUCUMIS](./assets/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

## Aperçu

Ce dépôt est celui de **RDCore.Web**, le cadriciel web de [RDCore](https://github.com/rubberduck-vba/RDCore). RDCore.Web sert les modules de classe d'un projet RD-VBA au moyen d'ASP.NET Core. Des annotations Rubberduck comme `'@Controller`, `'@HttpGet` et `'@HttpPost` décrivent les points de terminaison, et l'interface peut être toute application Node.js.

Le modèle du langage RD-VBA vient du paquet [RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK). La documentation est sur le [site de RDCore.Web](https://rubberduck-vba.github.io/RDCore.Web/index.fr.html).

[![Build and Test](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml/badge.svg)](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml)
[![Coverage](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/rubberduck-vba/RDCore.Web/badges/coverage.json)](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml)

### État

RDCore.Web associe les points de terminaison d'une application à leurs routes et les sert au moyen d'ASP.NET Core. Il lit les points de terminaison dans les annotations de la source d'un module, et son hôte exécute le programme que `rdc compose` compose à partir d'un projet : chaque machine est une session d'exécution RDCore de ce programme.

| Partie | État |
|---|---|
| Les points de terminaison de l'annotation `'@Controller` et de celles des méthodes HTTP, `'@HttpGet`, `'@HttpPost`, `'@HttpPut`, `'@HttpPatch`, `'@HttpDelete`, `'@HttpHead` et `'@HttpOptions` : la méthode HTTP, la route sous celle du contrôleur, et la vérification que chaque paramètre de route nomme un paramètre de la procédure | Fonctionne, à partir du nom et de l'argument de chaque annotation. |
| Le bassin de machines : chaque requête s'exécute seule sur une machine, et une requête qui ne trouve aucune machine libre en attend une sans retenir de fil d'exécution | Fonctionne. Le bassin croît de son minimum à son maximum, réinitialise chaque machine après chaque requête, et recycle une machine après un nombre fixé de requêtes ou après une requête qui ne s'est pas terminée. Une requête qui dépasse son échéance est annulée, et une machine qui ne s'arrête pas est remplacée. Un bassin d'une seule machine sert ses requêtes une à la fois. |
| La liaison : une valeur de route ou de chaîne de requête au paramètre de la procédure qui porte son nom, comme chaîne; le corps JSON d'un `POST`, d'un `PUT` ou d'un `PATCH` au paramètre que nomme `'@FromBody`, sinon au premier paramètre que sa route ne lie pas, et celui d'un `DELETE` au seul paramètre que nomme `'@FromBody` | Fonctionne. |
| Les diagnostics de la liaison du corps : [RDW00001](docs/diagnostics/rdw00001.md) là où aucun `'@FromBody` ne nomme le paramètre du corps, avec un correctif rapide qui l'ajoute, et [RDW00002](docs/diagnostics/rdw00002.md) à chaque autre paramètre d'une action qui prend un corps, que sa route ne lie pas | Fonctionne, dans une plateforme RDCore qui charge l'extension RDWeb. |
| Un diagnostic des objets d'une classe qu'une action reçoit ou retourne : [RDW00003](docs/diagnostics/rdw00003.md) au paramètre du corps ou au nom de l'action, qui nomme chaque membre qui ne revient pas tel qu'il part en JSON | Fonctionne, dans une plateforme RDCore qui charge l'extension RDWeb. |
| Les réponses : la valeur de la procédure en JSON (`200`), aucune valeur (`204`), une erreur d'exécution en `500` avec un corps de détails du problème (RFC 9457) qui contient le numéro et le code de l'erreur, et les [résultats](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.5.0.responses.html#54-results) de `RDWeb.Results`, comme `Status(404, "No order 7.")`, avec [RDW00007](docs/diagnostics/rdw00007.md) à un code littéral qui n'est pas un code d'état HTTP | Fonctionne. Un projet référence la bibliothèque `RDWeb`, et donc `RDWeb.Results`, quand il est dans l'espace de travail des bibliothèques de RDCore.Web (`library/.rdworkspace`). |
| L'hôte : le programme d'une composition (`--RDWeb:Composition`), ses points de terminaison servis par un bassin et par des machines gardées, les fichiers de sa racine web, et l'hôte externe de ses propres machines | Fonctionne. La procédure d'un module de classe s'exécute, pour chaque requête, sur une nouvelle instance de la classe, ou sur l'objet que retourne sa fabrique quand la classe a une instance par défaut. |
| Le [document OpenAPI](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.9.0.openapi.html) des points de terminaison, à `/openapi/v1.json` : une opération pour chaque point de terminaison, avec les JSON Schemas de ses paramètres, de son corps et de sa valeur, et sa page Swagger UI à `/swagger` | Fonctionne. Servis par défaut dans l'environnement Development, où `dotnet run` démarre l'hôte; `--RDWeb:OpenApi true` ou `false` en décide dans tout autre. |

Les annotations d'un module contrôleur :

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

`Hello` est le point de terminaison `GET /api/hello/{name}`, et sa route lie `name`. L'hôte le sert à partir de la composition de son projet ([Hébergement](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.7.0.hosting.html#72-the-rdcoreweb-host)).

## Installation

La dernière version est [v0.1.0-alpha](https://github.com/rubberduck-vba/RDCore.Web/releases/tag/v0.1.0-alpha), une préversion alpha. Elle ne joint aucun fichier : RDCore.Web se compile à partir de ses sources à cette étiquette ([Compiler à partir des sources](#compiler-à-partir-des-sources)). À partir de la racine du dépôt, `PublishExtension.ps1` compile l'hôte et le publie dans une plateforme RDCore comme extension RDWeb :

```
./PublishExtension.ps1 -PlatformRoot <dossier de la plateforme>
```

## La solution

| Projet | Ce que c'est |
|---|---|
| `RDCore.Web` | La bibliothèque du cadriciel, et le paquet NuGet du dépôt. Elle s'appuie sur RDCore.SDK et ASP.NET Core. |
| `RDCore.Web.Host` | L'hôte ASP.NET Core qui sert une application. Lancé par une plateforme RDCore, il est l'extension RDWeb, qui signale les diagnostics `RDW`; `PublishExtension.ps1` le publie dans le dossier `Extensions/RDCore.Web/` d'une plateforme. |
| `RDCore.Web.Tests` | Les tests (MSTest). |

## Compiler à partir des sources

Avec le [SDK .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0), à la racine du dépôt :

```powershell
dotnet build RDCore.Web.slnx
dotnet test RDCore.Web.slnx
```

Le paquet RDCore.SDK vient de nuget.org, à la version que fixe `Directory.Build.props` (`RDCoreSdkVersion`). Une compilation sur un paquet qui n'est pas publié passe sa version et sa source, avec `-p:RDCoreSdkVersion` et `-p:RestoreConfigFile`.

## Documentation

- [Aperçu](https://rubberduck-vba.github.io/RDCore.Web/overview.fr.html)
- [Premiers pas](https://rubberduck-vba.github.io/RDCore.Web/getting-started.fr.html)
- [Référence](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.html)
- [Diagnostics](https://rubberduck-vba.github.io/RDCore.Web/diagnostics/)
- [API](https://rubberduck-vba.github.io/RDCore.Web/api/)

## Voir aussi

- [La documentation de RDCore.Web](https://rubberduck-vba.github.io/RDCore.Web/index.fr.html)
- [RDCore](https://github.com/rubberduck-vba/RDCore) : la plateforme, son _runtime_ et son serveur de langage
- [RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK) : le modèle du langage et l'infrastructure commune sur lesquels reposent chaque composant et chaque extension de RDCore
- [RDCore.VSCode](https://github.com/rubberduck-vba/RDCore.VSCode) : l'extension pour Visual Studio Code
- [Code de conduite](https://github.com/rubberduck-vba/RDCore/blob/main/CODE_OF_CONDUCT.fr.md)
- [Contribuer](https://github.com/rubberduck-vba/RDCore/blob/main/CONTRIBUTING.md) : ouvert aux individus selon le [CLA de RDCore](https://github.com/rubberduck-vba/RDCore/blob/main/CLA.fr.md), une seule signature pour tous les dépôts de RDCore; les contributions corporatives sont prévues

> [!IMPORTANT]
> **Licence :** RDCore.Web est distribué sous la Licence publique générale GNU, version 3 ou toute version ultérieure ([LICENSE-GPLv3.md](LICENSE-GPLv3.md)). Le fichier de licence reproduit le texte officiel, en anglais. Une version française de la licence est disponible sur demande. Ce que vous construisez avec RDCore.Web vous appartient : [NOTICE.md](NOTICE.md) traite des applications construites avec RDCore.Web et du paquet RDCore.SDK.

<hr/>
<p align='center'><img alt='Logo™ 9562-7303 Québec inc.' src='./assets/vector-ducky.svg' style='width:200px; align:center;' /></p>
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center' style='font-size:8pt;'>
<small>© Copyright <strong>9562-7303 Québec inc.</strong> (2026)<br/><em>Seul, &quot;Rubberduck&quot; est utilisé pour fins de référence au projet open-source legacy <strong>utilisé publiquement ainsi depuis 2015</strong> et sans lien ni affiliation avec tout tiers détenteur d'une marque semblable dans quelque juridiction que ce soit.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; et &quot;VIVAT CUCUMIS&quot; sont des marques de commerce revendiquées par 9562-7303 Québec inc. (en attente); Toutes les marques appartiennent à leur détenteur respectif.<br/>RDCore.Web n'est pas un produit de Microsoft et n'est pas affilié à Microsoft, ni directement, ni indirectement.</em><br/><br/><em>If used alone, &quot;Rubberduck&quot; is used as a reference to the legacy open-source project <strong>the same way it has been used publicly since 2015</strong> and without any links or affiliation with any third-party trademark holders of a similar trademark in any jurisdiction.<br/>&quot;Rubberduck VBA&quot;, &quot;RDCore&quot; and &quot;VIVAT CUCUMIS&quot; are trademarks claimed by 9562-7303 Québec inc. (pending). All trademarks belong to their respective owners.<br/>RDCore.Web is not a Microsoft product and is not affiliated with Microsoft, directly or indirectly.</em></small>
</p>
