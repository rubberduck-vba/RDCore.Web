# Pour démarrer
<sup>_This document is available in [English](getting-started.md)_</sup>

Cette page construit et lance l'hôte de RDCore.Web, écrit un module contrôleur, le compose en un programme, l'appelle et donne ses
services à un contrôleur. Elle suppose une ligne de commande, [Git](https://git-scm.com/), le
[SDK .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0) et `rdc`, la ligne de commande de RDCore, compilée à partir du référentiel
[RDCore](https://github.com/rubberduck-vba/RDCore). Elle ne suppose aucune connaissance d'ASP.NET Core :
l'[aperçu](overview.fr.md) explique comment RDCore.Web s'en sert.

---
## 1. Construire et tester

```powershell
git clone https://github.com/rubberduck-vba/RDCore.Web.git
cd RDCore.Web
dotnet build RDCore.Web.slnx
dotnet test RDCore.Web.slnx
```

|Projet|Ce que c'est|
|---|---|
|`RDCore.Web`|La bibliothèque du cadriciel.|
|`RDCore.Web.Host`|L'application ASP.NET Core qui sert les points de terminaison et les pages d'une application.|
|`RDCore.Web.Tests`|Les tests.|

---
## 2. Lancer l'hôte

```powershell
dotnet run --project RDCore.Web.Host
```

L'hôte écrit l'adresse où il écoute, `http://localhost:5000` par défaut;
[Kestrel](https://learn.microsoft.com/fr-fr/aspnet/core/fundamentals/servers/kestrel) explique comment la changer. Ouvrez cette adresse dans un navigateur :
l'hôte sert `index.html` depuis son dossier `wwwroot`, une page avec une case **Name** et un bouton **Call**. Sans programme, l'hôte ne sert que sa page.
Avec `RDWeb:StaticFiles:HtmlPages` à `true`, une page `about.html` se trouve à `/about`
([Static Files](specs/rdweb.7.0.hosting.md#75-static-files), en anglais).
Ctrl+C arrête l'hôte.

`RDWebHostApplicationTests.TheRoot_ServesThePage_WhichLoadsItsScript` fixe la page.

---
## 3. Écrire un module contrôleur

La page appelle ce point de terminaison, `GET /api/hello/{name}`. Dans un nouveau dossier, `Hello`, enregistrez ce module de classe sous `Greetings.cls` :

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

|Ligne|Ce qu'elle déclare|
|---|---|
|`'@Controller("api")`|Le module de classe est un contrôleur. Sa route, `api`, préfixe les routes de ses points de terminaison. Elle va dans la section des déclarations du module.|
|`'@HttpGet("hello/{name}")`|`Hello` sert les requêtes `GET` sur `api/hello/{name}`. Elle va sur la ligne au-dessus de la procédure.|
|`{name}`|Un paramètre de route : il lie le paramètre `name` de la procédure, comme chaîne.|

Un paramètre de route qui ne nomme aucun paramètre de la procédure est une erreur.
La [référence de RDCore.Web](specs/rdweb.md), en anglais, donne les règles de chaque annotation.

`RDWebEndpointTests.AnHttpGetAnnotation_ServesTheProcedureForGet_OnTheControllersRouteAndItsOwn` et
`RDWebEndpointsHostingTests.TheRouteValues_BindTheirParameters_AsStrings` fixent le point de terminaison et sa liaison.

---
## 4. Composer le programme

À partir du dossier `Hello` :

```powershell
rdc new .
rdc compose .
```

`rdc new` écrit le fichier du projet, `.rdproj`, avec les modules du dossier. `rdc compose` écrit le programme dans `bin/Debug/Hello.rdcomposition`.

---
## 5. Lancer l'hôte avec le programme

À partir du dossier `RDCore.Web`, avec le chemin complet de la composition :

```powershell
dotnet run --project RDCore.Web.Host -- --RDWeb:Composition C:\chemin\vers\Hello\bin\Debug\Hello.rdcomposition
```

Le chemin est complet parce que `dotnet run` démarre l'hôte dans le dossier de son projet, d'où un chemin relatif serait lu. L'hôte charge le programme
et associe les points de terminaison de ses contrôleurs avant de servir une requête.
[§7.2 The RDCore.Web Host](specs/rdweb.7.0.hosting.md#72-the-rdcoreweb-host), en anglais, en donne les autres options.

Un programme lit les variables d'environnement du processus de l'hôte avec `Environ`, à moins que la politique d'exécution de la plateforme qui l'a
composé ne l'interdise
([Execution Policy](specs/rdweb.7.0.hosting.md#execution-policy), en anglais).

`RDWebHostApplicationTests.AComposition_IsLoadedFromItsFullPath_WithTheHostAsItsMachinesExternalHost_AndItsControllersEndpointsAreServed` fixe le
chargement et les points de terminaison.

---
## 6. L'appeler

Tapez un nom dans la page et choisissez **Call**, ou envoyez la requête depuis une ligne de commande :

```powershell
curl.exe -i http://localhost:5000/api/hello/World
```

```
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"greeting":"Hello, World!"}
```

Les arguments et la valeur de la procédure passent en JSON : le `Dictionary` qu'elle retourne est l'objet JSON de la réponse. La requête s'exécute sur une
machine du bassin de l'hôte, sur une nouvelle instance de `Greetings`. `RDWebEndpointsHostingTests.TheValueAProcedureReturns_IsTheJsonBodyOfTheResponse`
fixe cette réponse.

---
## 7. Le décrire

L'hôte sert un document OpenAPI de ses points de terminaison :

```powershell
curl.exe http://localhost:5000/openapi/v1.json
```

Son opération `Greetings_Hello` est `GET /api/hello/{name}`, avec les schémas JSON du paramètre et de la valeur de la procédure. Un générateur de clients le
lit : [§9.3 A TypeScript Client](specs/rdweb.9.0.openapi.md#93-a-typescript-client) en fait un client `fetch` typé.
`RDWebHostApplicationTests.TheOpenApiDocument_IsServed_WithTheProgramsSchemas` fixe le document.

Ouvrez <http://localhost:5000/swagger> dans un navigateur : la page liste l'opération, et **Try it out** l'appelle avec le `name` qui y est tapé.
L'hôte sert le document et la page dans l'environnement Development, que ses paramètres de lancement donnent à `dotnet run`; un hôte démarré autrement
les sert avec `--RDWeb:OpenApi true`.

---
## 8. Donner ses services à un contrôleur

`Greetings` n'a besoin que de son argument. Un contrôleur qui a besoin d'une liste de prix ou d'une horloge les reçoit comme services, comme le fait
ASP.NET Core avec l'[injection de dépendances](https://learn.microsoft.com/fr-fr/aspnet/core/fundamentals/dependency-injection). L'exemple
[`RDWebServices`](https://github.com/rubberduck-vba/RDCore.Web/tree/main/RDCore.Web.Tests/Samples/RDWebServices) répond ce que coûterait une
commande. Son module standard `Program` inscrit ses services.

La forme courte d'une inscription nomme l'interface et la classe :

```vb
    builder.Services.AddScoped IPriceList, ShopPrices
    builder.Services.AddScoped IQuoteCalculator, QuoteCalculator
```

RDWeb appelle le `Create` de la classe, et lui donne les services que nomment ses paramètres; une classe sans `Create` est créée avec `New`. L'interface
et la classe ont toutes deux `VB_PredeclaredId = True`, qui fait de leurs noms des valeurs. Sous `Option Explicit`, un nom mal tapé est une erreur de
compilation. RDWeb ne prend que la classe : là où le `AddSingleton` d'ASP.NET Core prend aussi un objet, RDWeb en refuse un comme `New ShopPrices`; ce
dont un service a besoin va donc dans son `Create`.

L'exemple inscrit chaque service avec deux chaînes, qui nomment une fonction qui le crée :

```vb
Public Sub Run(ByVal builder As RDWeb.WebApplicationBuilder)
    ' the type a parameter asks for, then the function that makes one.
    builder.Services.AddScoped "IPriceList", "Factories.PriceList"
    builder.Services.AddScoped "IQuoteNotes", "Factories.RequestNotes"
    builder.Services.AddScoped "IQuoteCalculator", "Factories.Calculator"
End Sub
```

La première chaîne est un type, une interface ou une classe du projet. La seconde est une fonction publique d'un module standard qui en retourne un. Un
service qui a besoin d'autres services les déclare comme paramètres de sa fonction :

```vb
Public Function Calculator(ByVal prices As IPriceList, ByVal notes As IQuoteNotes) As IQuoteCalculator
    Set Calculator = QuoteCalculator.Create(prices, notes)
End Function
```

Un contrôleur les déclare comme paramètres de son `Create`, qui crée le contrôleur de chaque requête :

```vb
Public Function Create(ByVal calculator As IQuoteCalculator, ByVal notes As IQuoteNotes) As QuotesController
    Dim made As QuotesController
    Set made = New QuotesController
    made.Inject calculator, notes
    Set Create = made
End Function
```

Pour une requête, RDWeb crée la liste de prix et les notes, puis le calculateur, puis le contrôleur. `Create` s'exécute sur l'instance par défaut de la
classe : la classe a donc `VB_PredeclaredId = True`.

|RDCore.Web|ASP.NET Core|
|---|---|
|`Program.Run`, qui reçoit le `builder`|`Program.cs`, après `WebApplication.CreateBuilder(args)`|
|`AddScoped IPriceList, ShopPrices`|`AddScoped<IPriceList, ShopPrices>()`|
|`AddScoped "IPriceList", "Factories.PriceList"`|`AddScoped<IPriceList>(services => new ShopPrices())`|
|Le `Create` d'un contrôleur|Le constructeur d'un contrôleur|
|`Run` se termine|`app.Run()`|

Il n'y a pas de `app.Run()` à appeler. L'hôte exécute `Program.Run` une fois, à son démarrage, et sert les requêtes une fois que `Run` se termine. Si
`Run` finit par une erreur, ou si un paramètre demande un service qui n'est pas inscrit, l'hôte s'arrête et dit pourquoi.

### Lire un paramètre de configuration

La fonction d'un service, le `Create` d'un contrôleur, un filtre ou une action qui déclare un paramètre `As RDWeb.Configuration` reçoit toute la configuration
de l'hôte, comme ASP.NET Core donne un `IConfiguration`. Rien ne l'inscrit :

```vb
Public Function Mailer(ByVal settings As RDWeb.Configuration) As IMailer
    Set Mailer = SmtpMailer.Create(settings.Item("Mail:Host"))
End Function
```

`Mail:Host` est `Host` dans la section `Mail` de `appsettings.json`, ou la variable d'environnement `Mail__Host`. `Program.Run` lit la même configuration
avec `builder.Configuration`. Une clé qui n'a pas de valeur donne `Empty`. L'hôte lit sa configuration à son démarrage : redémarrez-le pour en changer une
valeur.

### Le démarrer

Le projet référence la bibliothèque `RDWeb` par son nom, dans les `References` de son `.rdproj`. Le `rdc` qui le compose est celui d'une plateforme qui a
l'extension RDWeb, que publie `PublishExtension.ps1`. À partir du dossier `RDCore.Web` :

```powershell
rdc compose RDCore.Web.Tests/Samples/RDWebServices
dotnet run --project RDCore.Web.Host -- --RDWeb:Composition C:\chemin\vers\RDCore.Web\RDCore.Web.Tests\Samples\RDWebServices\bin\Debug\RDWebServices.rdcomposition
curl.exe http://localhost:5000/api/quotes/duck/12
```

```
{"Item":"duck","Quantity":12,"Total":27,"Notes":["10% off for a dozen or more."]}
```

F5 et `rdc run` ne démarrent pas un projet web. Ils démarrent un programme à une procédure qui ne prend aucun argument, ou seulement un `ParamArray`, et
`Program.Run` prend le `builder` de l'hôte : `rdc run` répond [RDC30001](https://rubberduck-vba.github.io/RDCore/diagnostics/rdc30001.html), aucun point d'entrée. C'est l'hôte
qui le démarre, comme ci-dessus.

### Combien de temps dure un service

|Inscrit avec|Un nouvel objet est créé|
|---|---|
|`AddScoped`|Pour chaque requête. Tout ce qui est créé pour la requête reçoit le même : le calculateur ajoute une note, et le contrôleur la lit.|
|`AddTransient`|Pour chaque paramètre qui en a besoin.|
|`AddSingleton`|Pour chaque machine. Une machine du bassin s'en défait après chaque requête : il y dure donc une requête, comme un service `Scoped`. Il ne survit à la requête que sur une [machine gardée](specs/rdweb.6.0.machines.md#62-kept-machines).|

Un singleton d'ASP.NET Core est un seul objet pour toute l'application. Dans RDCore.Web, un compteur ou un cache dans un singleton est vide de nouveau à
la requête suivante du bassin. Gardez ce qui doit durer hors du programme, ou sur une machine gardée.
[§7.3 The Request Dispatch](specs/rdweb.7.0.hosting.md#73-the-request-dispatch), en anglais, en donne les règles.

`RDWebServicesIntegrationTests.AControllersCreate_IsGivenTheServicesProgramRunRegisters_EachMadeWithTheServicesItNeeds`,
`RDWebServicesIntegrationTests.TheNextRequestOfAMachine_IsGivenTheSameObject_OnlyOfASingleton_OnAKeptMachine` et
`RDWebHostDispatchTests.AServiceTwoParametersTake_IsMadeOnce_WhenScoped_AndOnceForEach_WhenTransient` fixent les services et leur durée.

---
## Pour la suite

- [Aperçu](overview.fr.md) : comment s'agencent les parties, et leur lien avec ASP.NET Core.
- [Référence de RDCore.Web](specs/rdweb.md) : la syntaxe et les règles de chaque partie (en anglais).
- [Référence de l'API](xref:RDCore.Web.Endpoints) : les types .NET (en anglais).

---
[ACCUEIL](index.fr.md) • [HOME](index.md) | [APERÇU](overview.fr.md) • [OVERVIEW](overview.md) | DÉMARRER • [GET STARTED](getting-started.md) | [RDCore](https://rubberduck-vba.github.io/RDCore/index.fr.html) | [SDK](https://rubberduck-vba.github.io/RDCore.SDK/api/RDCore.SDK.html) | 🌐 [rubberduckvba.ca](https://rubberduckvba.ca)

---
