# RDCore.Web
<sup>_This document is available in [English](index.md)_</sup>

![VIVAT CUCUMIS](images/vivat-cucumis-stonecore.png)
<h6 align='center'>V I V A T ❤️ C U C U M I S ™</h6>
<p align='center'><small><a href='https://rubberduckvba.ca'>rubberduckvba.ca</a></small></p>
<hr/>

> [!NOTE]
> RDCore.Web est une préversion alpha ([v0.4.0-alpha](https://github.com/rubberduck-vba/RDCore.Web/releases/tag/v0.4.0-alpha)). Son hôte sert les points de terminaison d'un programme composé : voir [Ce qui fonctionne](#ce-qui-fonctionne).

---
## Ce que c'est

**RDCore.Web** est le cadriciel web de [RDCore](https://rubberduck-vba.github.io/RDCore/index.fr.html). Il sert les procédures des modules d'un projet RD-VBA comme points de terminaison HTTP, au moyen d'ASP.NET Core. Des annotations Rubberduck en commentaire les déclarent : `'@Controller` sur le module, `'@HttpGet` et `'@HttpPost` sur ses procédures. Les arguments et la valeur d'une procédure passent en JSON, alors l'interface peut être toute application qui envoie des requêtes HTTP, comme une application Node.js ou React.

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

`Hello` est le point de terminaison `GET /api/hello/{name}`. Pour VBA, les annotations sont des commentaires : le module se compile en VBA tel quel.

---
## Ce qui fonctionne

|Partie|État|
|---|---|
|Les points de terminaison de `'@Controller` et des annotations des méthodes HTTP : `'@HttpGet`, `'@HttpPost`, `'@HttpPut`, `'@HttpPatch`, `'@HttpDelete`, `'@HttpHead` et `'@HttpOptions`, chacune avec la route sous celle du contrôleur|Fonctionne : lus de l'analyse d'un module.|
|La liaison : les valeurs de la route et de la chaîne de requête aux paramètres de leur nom; le corps JSON d'un `POST`, d'un `PUT` ou d'un `PATCH` au paramètre que nomme `'@FromBody`, sinon au premier que sa route ne lie pas, et celui d'un `DELETE` au seul paramètre que nomme `'@FromBody`|Fonctionne.|
|Les réponses : la valeur de la procédure en JSON (`200`), aucune valeur (`204`), une valeur qui ne convient pas à son paramètre en `400`, une erreur d'exécution en `500`, chacune avec un corps « problem details », et les [résultats](specs/rdweb.5.0.responses.md#54-results) de `RDWeb.Results`, comme `Status(404, "No order 7.")`|Fonctionne.|
|Un bassin de machines, chacune n'exécutant qu'une requête à la fois : il croît jusqu'à son maximum, réinitialise chaque machine après chaque requête, et recycle une machine après un nombre fixé de requêtes|Fonctionne.|
|Les machines gardées : une machine pour chaque clé d'un contrôleur qui a `'@KeptMachine`, créée par `'@NewMachine` et jamais réinitialisée entre ses requêtes|Fonctionne.|
|Les services et le démarrage : `Program.Run`, les classes `'@Service`, les fabriques des contrôleurs qui ont une instance par défaut, les filtres, et une seule fonction pour les erreurs de tous les contrôleurs|Fonctionne.|
|Les valeurs JSON : les objets des classes de l'espace de travail, les tableaux typés et `Collection`, et la bibliothèque `RDJson` pour le code VBA|Fonctionne, dans les arguments et la valeur d'un point de terminaison, et dans le code VBA.|
|Les bases de données : du SQL constant sur une base PostgreSQL de la configuration de l'hôte, ses valeurs données par `@Nom`, au moyen de [`RDWeb.Databases`](specs/rdweb.11.0.databases.md)|Fonctionne.|
|Le [document OpenAPI](specs/rdweb.9.0.openapi.md) à `/openapi/v1.json`, et sa page Swagger UI à `/swagger`|Fonctionne, par défaut dans l'environnement Development.|
|Les [diagnostics](diagnostics/rdw00001.md) `RDW`, chacun avec sa page|Fonctionne dans une plateforme RDCore qui charge l'extension RDWeb.|
|L'hôte : le programme d'une composition (`--RDWeb:Composition`), ses points de terminaison, les fichiers de sa racine web, et l'hôte externe de ses propres machines|Fonctionne.|
|Un site public : des pages HTML à des adresses propres, votre propre page `404`, la mise en cache longue d'un dossier de la racine web ([fichiers statiques](specs/rdweb.7.0.hosting.md#75-static-files)) et vos [en-têtes de réponse](specs/rdweb.7.0.hosting.md#76-response-headers)|Fonctionne, quand la configuration de l'hôte les demande.|

---
## Pour la suite

|Page|À lire pour|
|---|---|
|[Aperçu](overview.fr.md)|Voir comment un module de classe annoté devient des points de terminaison, et le lien entre RDCore.Web, ASP.NET Core et un projet Excel ou Access.|
|[Pour démarrer](getting-started.fr.md)|Construire et lancer l'hôte, écrire un module contrôleur et l'appeler.|
|[Référence](specs/rdweb.md)|Consulter la syntaxe et les règles de chaque partie (en anglais).|
|[Diagnostics](diagnostics/rdw00001.md)|Consulter chaque diagnostic `RDW`.|
|[API](xref:RDCore.Web.Endpoints)|Consulter les types .NET qui les implémentent (en anglais).|
|[Dépôt RDCore.Web](https://github.com/rubberduck-vba/RDCore.Web)|Lire le code source et la façon de le construire.|

---
ACCUEIL • [HOME](index.md) | [APERÇU](overview.fr.md) • [OVERVIEW](overview.md) | [DÉMARRER](getting-started.fr.md) • [GET STARTED](getting-started.md) | [RDCore](https://rubberduck-vba.github.io/RDCore/index.fr.html) | [SDK](https://rubberduck-vba.github.io/RDCore.SDK/api/RDCore.SDK.html) | 🌐 [rubberduckvba.ca](https://rubberduckvba.ca)

---
