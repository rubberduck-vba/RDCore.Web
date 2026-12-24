# AVIS
<sup>_[English version](#notice) follows_</sup>

**RDCore.Web** — © Copyright **9562-7303 Québec inc.** (2026)

Ce fichier accompagne le code source de RDCore.Web.

## Licences

- ⚖️ **GPLv3 ou toute version ultérieure** — voir [LICENSE-GPLv3.md](LICENSE-GPLv3.md) : **RDCore.Web**, soit tout le code source de ce référentiel et, dans ce qu'une compilation en produit, les bibliothèques RDCore.Web et RDCore.Web.Runtime et l'hôte ASP.NET Core (RDCore.Web.Host).
- ⚖️ **RDCore.Runtime.Hosting** — l'hôte (RDCore.Web.Host) contient aussi `RDCore.External.dll`, `RDCore.External.Forms.dll`, `RDCore.External.Windows.dll`, `RDCore.Runtime.dll`, `RDCore.Runtime.Hosting.dll`, `RDCore.Runtime.LanguageCore.dll`, `RDCore.Runtime.Support.dll` et `RDCore.Symbols.dll`, avec leurs _assemblies_ satellites françaises dans `fr/`. Ils proviennent du paquet NuGet **RDCore.Runtime.Hosting**, publié sous licence **GPLv3 ou toute version ultérieure** (`GPL-3.0-or-later`), dont le texte est dans [LICENSE-GPLv3.md](LICENSE-GPLv3.md). Leur code source est dans [rubberduck-vba/RDCore](https://github.com/rubberduck-vba/RDCore), à l'étiquette `v<version>`, où la version est celle du paquet, que `RDCore.Web.Host.deps.json` indique.
- ⚖️ **RDCore.SDK** — ce qu'une compilation produit contient aussi `RDCore.SDK.dll` et `RDCore.SDK.Protocols.dll`, avec leurs _assemblies_ satellites françaises `fr/RDCore.SDK.resources.dll` et `fr/RDCore.SDK.Protocols.resources.dll`. Ils proviennent des paquets NuGet **RDCore.SDK** et **RDCore.SDK.Protocols**, publiés sous licence **MIT** à partir de [rubberduck-vba/RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK) et de [rubberduck-vba/RDCore.SDK.Protocols](https://github.com/rubberduck-vba/RDCore.SDK.Protocols).
- ⚖️ **Swagger UI** — l'hôte (RDCore.Web.Host) contient aussi `Swashbuckle.AspNetCore.SwaggerUI.dll`, du paquet NuGet **Swashbuckle.AspNetCore.SwaggerUI**, publié sous licence **MIT** à partir de [domaindrivendev/Swashbuckle.AspNetCore](https://github.com/domaindrivendev/Swashbuckle.AspNetCore). Il contient les fichiers web de [Swagger UI](https://github.com/swagger-api/swagger-ui), publiés sous licence **Apache-2.0**. Leur fichier NOTICE porte cette attribution :
  ```text
  swagger-ui
  Copyright 2020-2021 SmartBear Software Inc.
  ```
  Les bibliothèques réunies dans les scripts et la feuille de style de Swagger UI sont énumérées, avec leurs licences, dans `THIRD-PARTY-NOTICES.swagger-ui-dist.txt`.

- ⚖️ **Authentification par jeton porteur** — ce qu'une compilation produit contient aussi `Microsoft.AspNetCore.Authentication.JwtBearer.dll`, du paquet NuGet du même nom publié sous licence **MIT** à partir de [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore), les _assemblies_ `Microsoft.IdentityModel.*.dll` et `System.IdentityModel.Tokens.Jwt.dll` qu'il apporte, publiées sous licence **MIT** à partir de [AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet), et `Microsoft.Bcl.Cryptography.dll`, publiée sous licence **MIT** à partir de [dotnet/runtime](https://github.com/dotnet/runtime).
- ⚖️ **Npgsql** — ce qu'une compilation produit contient aussi `Npgsql.dll`, du paquet NuGet **Npgsql**, publié sous la licence **PostgreSQL** à partir de [npgsql/npgsql](https://github.com/npgsql/npgsql). Voici son avis de droit d'auteur et le texte de sa licence, en anglais :
  ```text
  Copyright (c) 2002-2026, Npgsql

  Permission to use, copy, modify, and distribute this software and its
  documentation for any purpose, without fee, and without a written agreement
  is hereby granted, provided that the above copyright notice and this
  paragraph and the following two paragraphs appear in all copies.

  IN NO EVENT SHALL NPGSQL BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT,
  SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST PROFITS,
  ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF
  Npgsql HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

  NPGSQL SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT LIMITED
  TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR
  PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS, AND Npgsql
  HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT, UPDATES, ENHANCEMENTS,
  OR MODIFICATIONS.
  ```
- ⚖️ **SkiaSharp, HarfBuzzSharp et ANGLE** — l'hôte publié pour Windows ou macOS contient aussi des bibliothèques natives de paquets NuGet que **RDCore.Runtime.Hosting** apporte : pour Windows, celles de **SkiaSharp.NativeAssets.Win32** et de **HarfBuzzSharp.NativeAssets.Win32**, publiés sous licence **MIT**, et d'**Avalonia.Angle.Windows.Natives**, dont la licence est ci-dessous; pour macOS, celles de **SkiaSharp.NativeAssets.macOS** et de **HarfBuzzSharp.NativeAssets.macOS**, publiés sous licence **MIT**.
- ⚖️ **Licence MIT** — les avis de droit d'auteur de ces paquets, publiés sous cette licence, puis son texte, en anglais :
  - **Swashbuckle.AspNetCore.SwaggerUI** : `Copyright (c) 2016 Richard Morris`
  - **Microsoft.AspNetCore.Authentication.JwtBearer** et **Microsoft.Bcl.Cryptography** : `Copyright (c) .NET Foundation and Contributors`, `All rights reserved.`
  - **Microsoft.IdentityModel.Abstractions**, **Microsoft.IdentityModel.JsonWebTokens**, **Microsoft.IdentityModel.Logging**, **Microsoft.IdentityModel.Protocols**, **Microsoft.IdentityModel.Protocols.OpenIdConnect**, **Microsoft.IdentityModel.Tokens** et **System.IdentityModel.Tokens.Jwt** : `Copyright (c) Microsoft Corporation`
  - **SkiaSharp.NativeAssets.Win32**, **SkiaSharp.NativeAssets.macOS**, **HarfBuzzSharp.NativeAssets.Win32** et **HarfBuzzSharp.NativeAssets.macOS** : `Copyright (c) 2015-2016 Xamarin, Inc.`, `Copyright (c) 2017-2018 Microsoft Corporation.`

  ```text
  Permission is hereby granted, free of charge, to any person obtaining a copy
  of this software and associated documentation files (the "Software"), to deal
  in the Software without restriction, including without limitation the rights
  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
  copies of the Software, and to permit persons to whom the Software is
  furnished to do so, subject to the following conditions:

  The above copyright notice and this permission notice shall be included in all
  copies or substantial portions of the Software.

  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
  SOFTWARE.
  ```

- ⚖️ **ANGLE** — la licence d'**Avalonia.Angle.Windows.Natives**, en anglais :
  ```text
  // Copyright 2018 The ANGLE Project Authors.
  // All rights reserved.
  //
  // Redistribution and use in source and binary forms, with or without
  // modification, are permitted provided that the following conditions
  // are met:
  //
  //     Redistributions of source code must retain the above copyright
  //     notice, this list of conditions and the following disclaimer.
  //
  //     Redistributions in binary form must reproduce the above
  //     copyright notice, this list of conditions and the following
  //     disclaimer in the documentation and/or other materials provided
  //     with the distribution.
  //
  //     Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
  //     Ltd., nor the names of their contributors may be used to endorse
  //     or promote products derived from this software without specific
  //     prior written permission.
  //
  // THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
  // "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
  // LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
  // FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
  // COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
  // INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
  // BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
  // LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
  // CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
  // LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
  // ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
  // POSSIBILITY OF SUCH DAMAGE.
  ```

- ⚖️ **THIRD-PARTY-NOTICES.txt** — un paquet d'extension de RDCore.Web contient aussi ce fichier, qui provient de la plateforme RDCore. Il contient le texte de la licence **Apache-2.0**, ainsi que les licences et les avis des autres paquets que **RDCore.Runtime.Hosting** apporte.
- ⚖️ **THIRD-PARTY-NOTICES.&lt;paquet&gt;.txt** — une copie publiée de l'hôte contient aussi les avis de tiers de chaque paquet NuGet qui vient avec les siens, tels que le paquet les donne : `THIRD-PARTY-NOTICES.Microsoft.AspNetCore.Authentication.JwtBearer.txt`, `THIRD-PARTY-NOTICES.Microsoft.Bcl.AsyncInterfaces.txt`, `THIRD-PARTY-NOTICES.Microsoft.Bcl.Cryptography.txt`, `THIRD-PARTY-NOTICES.SkiaSharp.NativeAssets.<système>.txt` et `THIRD-PARTY-NOTICES.HarfBuzzSharp.NativeAssets.<système>.txt`, où le système est `Win32`, `Linux` ou `macOS`.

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

- ⚖️ **GPLv3 or later** — see [LICENSE-GPLv3.md](LICENSE-GPLv3.md): **RDCore.Web**, that is all the source code in this repository and, in what a build of it produces, the RDCore.Web and RDCore.Web.Runtime libraries and the ASP.NET Core host (RDCore.Web.Host).
- ⚖️ **RDCore.Runtime.Hosting** — the host (RDCore.Web.Host) also contains `RDCore.External.dll`, `RDCore.External.Forms.dll`, `RDCore.External.Windows.dll`, `RDCore.Runtime.dll`, `RDCore.Runtime.Hosting.dll`, `RDCore.Runtime.LanguageCore.dll`, `RDCore.Runtime.Support.dll` and `RDCore.Symbols.dll`, with their French satellite assemblies in `fr/`. They come from the **RDCore.Runtime.Hosting** NuGet package, published under the **GPLv3 or later** licence (`GPL-3.0-or-later`), whose text is in [LICENSE-GPLv3.md](LICENSE-GPLv3.md). Their source code is in [rubberduck-vba/RDCore](https://github.com/rubberduck-vba/RDCore), at the tag `v<version>`, where the version is the package's, which `RDCore.Web.Host.deps.json` gives.
- ⚖️ **RDCore.SDK** — what a build produces also contains `RDCore.SDK.dll` and `RDCore.SDK.Protocols.dll`, with their French satellite assemblies `fr/RDCore.SDK.resources.dll` and `fr/RDCore.SDK.Protocols.resources.dll`. They come from the **RDCore.SDK** and **RDCore.SDK.Protocols** NuGet packages, published under the **MIT** licence from [rubberduck-vba/RDCore.SDK](https://github.com/rubberduck-vba/RDCore.SDK) and [rubberduck-vba/RDCore.SDK.Protocols](https://github.com/rubberduck-vba/RDCore.SDK.Protocols).
- ⚖️ **Swagger UI** — the host (RDCore.Web.Host) also contains `Swashbuckle.AspNetCore.SwaggerUI.dll`, from the **Swashbuckle.AspNetCore.SwaggerUI** NuGet package, published under the **MIT** licence from [domaindrivendev/Swashbuckle.AspNetCore](https://github.com/domaindrivendev/Swashbuckle.AspNetCore). It contains the web files of [Swagger UI](https://github.com/swagger-api/swagger-ui), published under the **Apache-2.0** licence. Their NOTICE file carries this attribution:
  ```text
  swagger-ui
  Copyright 2020-2021 SmartBear Software Inc.
  ```
  The libraries bundled in Swagger UI's scripts and style sheet are listed, with their licences, in `THIRD-PARTY-NOTICES.swagger-ui-dist.txt`.

- ⚖️ **Bearer token authentication** — what a build produces also contains `Microsoft.AspNetCore.Authentication.JwtBearer.dll`, from the NuGet package of that name published under the **MIT** licence from [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore), the `Microsoft.IdentityModel.*.dll` and `System.IdentityModel.Tokens.Jwt.dll` assemblies it brings, published under the **MIT** licence from [AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet), and `Microsoft.Bcl.Cryptography.dll`, published under the **MIT** licence from [dotnet/runtime](https://github.com/dotnet/runtime).
- ⚖️ **Npgsql** — what a build produces also contains `Npgsql.dll`, from the **Npgsql** NuGet package, published under the **PostgreSQL** licence from [npgsql/npgsql](https://github.com/npgsql/npgsql). Its copyright notice and the text of its licence:
  ```text
  Copyright (c) 2002-2026, Npgsql

  Permission to use, copy, modify, and distribute this software and its
  documentation for any purpose, without fee, and without a written agreement
  is hereby granted, provided that the above copyright notice and this
  paragraph and the following two paragraphs appear in all copies.

  IN NO EVENT SHALL NPGSQL BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT,
  SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST PROFITS,
  ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF
  Npgsql HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

  NPGSQL SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT LIMITED
  TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR
  PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS, AND Npgsql
  HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT, UPDATES, ENHANCEMENTS,
  OR MODIFICATIONS.
  ```
- ⚖️ **SkiaSharp, HarfBuzzSharp and ANGLE** — the host published for Windows or macOS also contains native libraries from NuGet packages that **RDCore.Runtime.Hosting** brings: for Windows, those of **SkiaSharp.NativeAssets.Win32** and **HarfBuzzSharp.NativeAssets.Win32**, published under the **MIT** licence, and of **Avalonia.Angle.Windows.Natives**, whose licence is below; for macOS, those of **SkiaSharp.NativeAssets.macOS** and **HarfBuzzSharp.NativeAssets.macOS**, published under the **MIT** licence.
- ⚖️ **MIT licence** — the copyright notices of these packages, published under this licence, then its text:
  - **Swashbuckle.AspNetCore.SwaggerUI**: `Copyright (c) 2016 Richard Morris`
  - **Microsoft.AspNetCore.Authentication.JwtBearer** and **Microsoft.Bcl.Cryptography**: `Copyright (c) .NET Foundation and Contributors`, `All rights reserved.`
  - **Microsoft.IdentityModel.Abstractions**, **Microsoft.IdentityModel.JsonWebTokens**, **Microsoft.IdentityModel.Logging**, **Microsoft.IdentityModel.Protocols**, **Microsoft.IdentityModel.Protocols.OpenIdConnect**, **Microsoft.IdentityModel.Tokens** and **System.IdentityModel.Tokens.Jwt**: `Copyright (c) Microsoft Corporation`
  - **SkiaSharp.NativeAssets.Win32**, **SkiaSharp.NativeAssets.macOS**, **HarfBuzzSharp.NativeAssets.Win32** and **HarfBuzzSharp.NativeAssets.macOS**: `Copyright (c) 2015-2016 Xamarin, Inc.`, `Copyright (c) 2017-2018 Microsoft Corporation.`

  ```text
  Permission is hereby granted, free of charge, to any person obtaining a copy
  of this software and associated documentation files (the "Software"), to deal
  in the Software without restriction, including without limitation the rights
  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
  copies of the Software, and to permit persons to whom the Software is
  furnished to do so, subject to the following conditions:

  The above copyright notice and this permission notice shall be included in all
  copies or substantial portions of the Software.

  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
  SOFTWARE.
  ```

- ⚖️ **ANGLE** — the licence of **Avalonia.Angle.Windows.Natives**:
  ```text
  // Copyright 2018 The ANGLE Project Authors.
  // All rights reserved.
  //
  // Redistribution and use in source and binary forms, with or without
  // modification, are permitted provided that the following conditions
  // are met:
  //
  //     Redistributions of source code must retain the above copyright
  //     notice, this list of conditions and the following disclaimer.
  //
  //     Redistributions in binary form must reproduce the above
  //     copyright notice, this list of conditions and the following
  //     disclaimer in the documentation and/or other materials provided
  //     with the distribution.
  //
  //     Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
  //     Ltd., nor the names of their contributors may be used to endorse
  //     or promote products derived from this software without specific
  //     prior written permission.
  //
  // THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
  // "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
  // LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
  // FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
  // COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
  // INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
  // BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
  // LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
  // CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
  // LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
  // ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
  // POSSIBILITY OF SUCH DAMAGE.
  ```

- ⚖️ **THIRD-PARTY-NOTICES.txt** — an extension package of RDCore.Web also holds this file, from the RDCore platform. It has the text of the **Apache-2.0** licence, and the licences and notices of the other packages that **RDCore.Runtime.Hosting** brings.
- ⚖️ **THIRD-PARTY-NOTICES.&lt;package&gt;.txt** — a published copy of the host also holds the third-party notices of each NuGet package that comes with its own, as the package gives them: `THIRD-PARTY-NOTICES.Microsoft.AspNetCore.Authentication.JwtBearer.txt`, `THIRD-PARTY-NOTICES.Microsoft.Bcl.AsyncInterfaces.txt`, `THIRD-PARTY-NOTICES.Microsoft.Bcl.Cryptography.txt`, `THIRD-PARTY-NOTICES.SkiaSharp.NativeAssets.<system>.txt` and `THIRD-PARTY-NOTICES.HarfBuzzSharp.NativeAssets.<system>.txt`, where the system is `Win32`, `Linux` or `macOS`.

The licence file reproduces the official text of the licence, in English. A French version of this licence is available on request.

Third-party packages that a build of RDCore.Web includes remain under their own licences.

### Your applications are yours

The GPLv3 covers RDCore.Web itself, not the applications built with it. An application's RD-VBA and VBScript source code, its project files, its web frontend (any Node.js or other app), and whatever RDCore.Web builds, compiles or generates from them belong to their respective authors, who are free to license them as they please. This includes any part of RDCore.Web that a build or a deployment places in its output so that the application can run. Opening, analysing, running, debugging, building or serving an application with RDCore.Web places no obligation of the GPLv3 on that application.

## Trademarks

If used alone, "Rubberduck" is used as a reference to the legacy open-source project **the same way it has been used publicly since 2015** and without any links or affiliation with any third-party trademark holders of a similar trademark in any jurdisdiction.  
"Rubberduck VBA", "RDCore" and "VIVAT CUCUMIS" are trademarks claimed by 9562-7303 Québec inc. (pending). All trademarks belong to their respective owners.  
RDCore.Web is not a Microsoft product and is not affiliated with Microsoft, directly or indirectly.
