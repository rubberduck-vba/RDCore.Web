# RDCore.Web
<sup>_This document is available in [English](./README.md)_</sup>

![VIVAT CUCUMIS](./assets/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

## Aperçu

Ce dépôt est celui de **RDCore.Web**, le cadriciel web de [RDCore](https://github.com/rubberduck-vba/RDCore). RDCore.Web sert les modules d'un projet RD-VBA au moyen d'ASP.NET Core : des annotations Rubberduck comme `'@Controller`, `'@HttpGet` et `'@HttpPost` décrivent les points de terminaison, et l'interface peut être toute application Node.js. Il s'appuie sur le paquet [RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK).

[![Build and Test](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml/badge.svg)](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml)
[![Coverage](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/rubberduck-vba/RDCore.Web/badges/coverage.json)](https://github.com/rubberduck-vba/RDCore.Web/actions/workflows/build.yml)

## Installation

La dernière version est [v0.6.0-alpha](https://github.com/rubberduck-vba/RDCore.Web/releases/tag/v0.6.0-alpha), une préversion alpha. Elle ne joint aucun fichier : RDCore.Web se compile à partir de ses sources à cette étiquette ([Compiler à partir des sources](#compiler-à-partir-des-sources)). À partir de la racine du dépôt, `PublishExtension.ps1` compile l'hôte et le publie dans une plateforme [RDCore 0.8](https://github.com/rubberduck-vba/RDCore/releases/tag/v0.8.0-alpha) comme extension RDWeb :

```
./PublishExtension.ps1 -PlatformRoot <dossier de la plateforme>
```

## Compiler à partir des sources

Avec le [SDK .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0), à la racine du dépôt :

```powershell
dotnet build RDCore.Web.slnx
dotnet test RDCore.Web.slnx
```

| Projet | Ce que c'est |
|---|---|
| `RDCore.Web` | La bibliothèque du cadriciel. Elle s'appuie sur RDCore.SDK et ASP.NET Core. |
| `RDCore.Web.Host` | L'hôte ASP.NET Core qui sert une application. Lancé par une plateforme RDCore, il est l'extension RDWeb, qui signale les diagnostics `RDW`; `PublishExtension.ps1` le publie dans le dossier `Extensions/RDCore.Web/` d'une plateforme. |
| `RDCore.Web.Runtime` | La bibliothèque `RDWeb` que les projets RD-VBA référencent par son nom : le fournisseur qui exécute ses appels, que l'hôte donne à ses machines et que l'hôte d'environnement de la plateforme charge à partir du dossier de l'extension. Elle référence RDCore.SDK et Npgsql. |
| `RDCore.Web.Tests` | Les tests (MSTest). |

Le paquet RDCore.SDK vient de nuget.org, à la version que fixe `Directory.Build.props` (`RDCoreSdkVersion`). Une compilation sur un paquet qui n'est pas publié passe sa version et sa source, avec `-p:RDCoreSdkVersion` et `-p:RestoreConfigFile`.

## Documentation

- [Aperçu](https://rubberduck-vba.github.io/RDCore.Web/overview.fr.html)
- [Pour démarrer](https://rubberduck-vba.github.io/RDCore.Web/getting-started.fr.html)
- [Référence](https://rubberduck-vba.github.io/RDCore.Web/specs/rdweb.html)
- [Diagnostics](https://rubberduck-vba.github.io/RDCore.Web/diagnostics/rdw00001.html)
- [API](https://rubberduck-vba.github.io/RDCore.Web/api/RDCore.Web.Endpoints.html)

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
