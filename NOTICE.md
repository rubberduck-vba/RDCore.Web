# AVIS
<sup>_[English version](#notice) follows_</sup>

**RDCore.Web** — © Copyright **9562-7303 Québec inc.** (2026)

Ce fichier accompagne le code source de RDCore.Web.

## Licences

- ⚖️ **GPLv3 ou toute version ultérieure** — voir [LICENSE-GPLv3.md](LICENSE-GPLv3.md) : **RDCore.Web**, soit tout le code source de ce référentiel et, dans ce qu'une compilation en produit, la bibliothèque RDCore.Web et son hôte ASP.NET Core (RDCore.Web.Host).
- ⚖️ **RDCore.SDK** — ce qu'une compilation produit contient aussi `RDCore.SDK.dll` et `RDCore.SDK.Protocols.dll`, avec leurs _assemblies_ satellites françaises `fr/RDCore.SDK.resources.dll` et `fr/RDCore.SDK.Protocols.resources.dll`. Ils proviennent des paquets NuGet **RDCore.SDK** et **RDCore.SDK.Protocols**, publiés sous licence **MIT** à partir de [rubberduck-vba/RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK) et de [rubberduck-vba/RDCore.SDK.Protocols](https://github.com/rubberduck-vba/RDCore.SDK.Protocols).
- ⚖️ **Swagger UI** — l'hôte (RDCore.Web.Host) contient aussi `Swashbuckle.AspNetCore.SwaggerUI.dll`, du paquet NuGet **Swashbuckle.AspNetCore.SwaggerUI**, publié sous licence **MIT** à partir de [domaindrivendev/Swashbuckle.AspNetCore](https://github.com/domaindrivendev/Swashbuckle.AspNetCore). Il contient les fichiers web de [Swagger UI](https://github.com/swagger-api/swagger-ui), publiés sous licence **Apache-2.0**. Leur fichier NOTICE porte cette attribution :
  ```text
  swagger-ui
  Copyright 2020-2021 SmartBear Software Inc.
  ```

- ⚖️ **Authentification par jeton porteur** — ce qu'une compilation produit contient aussi `Microsoft.AspNetCore.Authentication.JwtBearer.dll`, du paquet NuGet du même nom publié sous licence **MIT** à partir de [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore), les _assemblies_ `Microsoft.IdentityModel.*.dll` et `System.IdentityModel.Tokens.Jwt.dll` qu'il apporte, publiées sous licence **MIT** à partir de [AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet), et `Microsoft.Bcl.Cryptography.dll`, publiée sous licence **MIT** à partir de [dotnet/runtime](https://github.com/dotnet/runtime).
- ⚖️ **Npgsql** — ce qu'une compilation produit contient aussi `Npgsql.dll`, du paquet NuGet **Npgsql**, publié sous la licence **PostgreSQL** à partir de [npgsql/npgsql](https://github.com/npgsql/npgsql). Voici son avis de droit d'auteur et le texte de sa licence, en anglais :
  ```text
  Copyright 2026 © The Npgsql Development Team

  Permission to use, copy, modify, and distribute this software and its documentation for any purpose, without fee, and without a written agreement is
  hereby granted, provided that the above copyright notice and this paragraph and the following two paragraphs appear in all copies.

  IN NO EVENT SHALL THE NPGSQL DEVELOPMENT TEAM BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT, SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST
  PROFITS, ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF THE NPGSQL DEVELOPMENT TEAM HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH
  DAMAGE.

  THE NPGSQL DEVELOPMENT TEAM SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
  A PARTICULAR PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS, AND THE NPGSQL DEVELOPMENT TEAM HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE,
  SUPPORT, UPDATES, ENHANCEMENTS, OR MODIFICATIONS.
  ```

Le fichier de licence reproduit le texte officiel de la licence, en anglais. Une version française de cette licence est disponible sur demande.

Les paquets tiers qu'une compilation de RDCore.Web inclut demeurent sous leurs propres licences.

### Vos applications vous appartiennent

La GPLv3 couvre RDCore.Web lui-même, et non les applications construites avec lui. Le code source RD-VBA et VBScript d'une application, ses fichiers de projet, son interface web (toute application Node.js ou autre), et tout ce que RDCore.Web en construit, compile ou génère appartiennent à leurs auteurs respectifs, qui sont libres de les placer sous la licence de leur choix. Cela comprend toute partie de RDCore.Web qu'une construction ou un déploiement place dans son résultat afin que l'application puisse s'exécuter. Ouvrir, analyser, exécuter, déboguer, construire ou servir une application avec RDCore.Web n'impose à cette application aucune obligation de la GPLv3.

## Marques de commerce

Seul, "Rubberduck" est utilisé pour fins de référence au projet open-source legacy **utilisé publiquement ainsi depuis 2015** et sans lien ni affiliation avec tout tiers détenteur d'une marque semblable dans quelque juridiction que ce soit.  
"Rubberduck VBA", "RDCore" et "VIVAT CUCUMIS" sont des marques de commerce revendiquées par 9562-7303 Québec inc. (en attente); Toutes les marques appartiennent à leur détenteur respectif.  
RDCore.Web n'est pas un produit de Microsoft et n'est pas affilié à Microsoft, ni directement, ni indirectement.


---

# NOTICE
<sup>_[Version française](#avis) ci-haut_</sup>

**RDCore.Web** — © Copyright **9562-7303 Québec inc.** (2026)

This file accompanies the RDCore.Web source code.

## Licences

- ⚖️ **GPLv3 or later** — see [LICENSE-GPLv3.md](LICENSE-GPLv3.md): **RDCore.Web**, that is all the source code in this repository and, in what a build of it produces, the RDCore.Web library and its ASP.NET Core host (RDCore.Web.Host).
- ⚖️ **RDCore.SDK** — what a build produces also contains `RDCore.SDK.dll` and `RDCore.SDK.Protocols.dll`, with their French satellite assemblies `fr/RDCore.SDK.resources.dll` and `fr/RDCore.SDK.Protocols.resources.dll`. They come from the **RDCore.SDK** and **RDCore.SDK.Protocols** NuGet packages, published under the **MIT** licence from [rubberduck-vba/RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK) and [rubberduck-vba/RDCore.SDK.Protocols](https://github.com/rubberduck-vba/RDCore.SDK.Protocols).
- ⚖️ **Swagger UI** — the host (RDCore.Web.Host) also contains `Swashbuckle.AspNetCore.SwaggerUI.dll`, from the **Swashbuckle.AspNetCore.SwaggerUI** NuGet package, published under the **MIT** licence from [domaindrivendev/Swashbuckle.AspNetCore](https://github.com/domaindrivendev/Swashbuckle.AspNetCore). It contains the web files of [Swagger UI](https://github.com/swagger-api/swagger-ui), published under the **Apache-2.0** licence. Their NOTICE file carries this attribution:
  ```text
  swagger-ui
  Copyright 2020-2021 SmartBear Software Inc.
  ```

- ⚖️ **Bearer token authentication** — what a build produces also contains `Microsoft.AspNetCore.Authentication.JwtBearer.dll`, from the NuGet package of that name published under the **MIT** licence from [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore), the `Microsoft.IdentityModel.*.dll` and `System.IdentityModel.Tokens.Jwt.dll` assemblies it brings, published under the **MIT** licence from [AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet), and `Microsoft.Bcl.Cryptography.dll`, published under the **MIT** licence from [dotnet/runtime](https://github.com/dotnet/runtime).
- ⚖️ **Npgsql** — what a build produces also contains `Npgsql.dll`, from the **Npgsql** NuGet package, published under the **PostgreSQL** licence from [npgsql/npgsql](https://github.com/npgsql/npgsql). Its copyright notice and the text of its licence:
  ```text
  Copyright 2026 © The Npgsql Development Team

  Permission to use, copy, modify, and distribute this software and its documentation for any purpose, without fee, and without a written agreement is
  hereby granted, provided that the above copyright notice and this paragraph and the following two paragraphs appear in all copies.

  IN NO EVENT SHALL THE NPGSQL DEVELOPMENT TEAM BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT, SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST
  PROFITS, ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF THE NPGSQL DEVELOPMENT TEAM HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH
  DAMAGE.

  THE NPGSQL DEVELOPMENT TEAM SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
  A PARTICULAR PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS, AND THE NPGSQL DEVELOPMENT TEAM HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE,
  SUPPORT, UPDATES, ENHANCEMENTS, OR MODIFICATIONS.
  ```

The licence file reproduces the official text of the licence, in English. A French version of this licence is available on request.

Third-party packages that a build of RDCore.Web includes remain under their own licences.

### Your applications are yours

The GPLv3 covers RDCore.Web itself, not the applications built with it. An application's RD-VBA and VBScript source code, its project files, its web frontend (any Node.js or other app), and whatever RDCore.Web builds, compiles or generates from them belong to their respective authors, who are free to license them as they please. This includes any part of RDCore.Web that a build or a deployment places in its output so that the application can run. Opening, analysing, running, debugging, building or serving an application with RDCore.Web places no obligation of the GPLv3 on that application.

## Trademarks

If used alone, "Rubberduck" is used as a reference to the legacy open-source project **the same way it has been used publicly since 2015** and without any links or affiliation with any third-party trademark holders of a similar trademark in any jurdisdiction.  
"Rubberduck VBA", "RDCore" and "VIVAT CUCUMIS" are trademarks claimed by 9562-7303 Québec inc. (pending). All trademarks belong to their respective owners.  
RDCore.Web is not a Microsoft product and is not affiliated with Microsoft, directly or indirectly.
