using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing.Patterns;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using System.Text;
using System.Text.Json.Nodes;

namespace RDCore.Web.Hosting;

/// <summary>
/// The OpenAPI 3.1 document of an RD-VBA application: an operation for each endpoint, its parameters and its body described by the JSON Schemas of the
/// procedure's parameters, and its responses by the schema of its value and by the problem details the host answers with.
/// </summary>
public static class RDWebOpenApi
{
    /// <summary>
    /// The path the host serves the document at.
    /// </summary>
    public const string DocumentPath = "/openapi/v1.json";

    /// <summary>
    /// What a reference to one of the document's schemas is, before its name: the schemas of the classes of the workspace are its components.
    /// </summary>
    public const string SchemaPrefix = "#/components/schemas/";

    // the schema of the problem details of an error response. A dot is in no class name, so no class's schema has this name.
    private const string Problem = "RDWeb.Problem";

    private const string JsonContent = "application/json";
    private const string ProblemContent = "application/problem+json";

    /// <summary>
    /// The document of the endpoints.
    /// </summary>
    /// <param name="title">The title of the document: the application's name.</param>
    /// <param name="endpoints">The endpoints, in the order the host maps them.</param>
    /// <param name="schemas">
    /// The JSON Schemas of the program's procedures, references to definitions written with <see cref="SchemaPrefix"/>
    /// (<see cref="IComposedProgram.JsonSchemasAsync"/>); <see langword="null"/> for a program that does not state them, whose operations have no
    /// schemas, and whose parameters are all required.
    /// </param>
    /// <param name="dispatched">
    /// Whether the host dispatches each request (Program.Run, services, filters), which answers a <c>Function</c> declared <c>As RDWeb.Result</c> with
    /// the result's status and body (<see cref="RDWebEndpoint.ReturnsResult"/>).
    /// </param>
    /// <returns>
    /// The document. Each endpoint is an operation of its route's path, named <c>Module_Procedure</c>, followed by its method when another operation
    /// has the name, tagged with its module, and summarized by its procedure's description; each module's tag is described by the module's. A route
    /// parameter is a <c>path</c> parameter, and any other parameter the request binds a <c>query</c> parameter, required unless it is <c>Optional</c>.
    /// A <c>POST</c>'s body parameter is its request body and a query parameter, required in neither: a request without a body binds it from the query
    /// string. Its components are the schemas the operations refer to.
    /// </returns>
    public static JsonObject DocumentOf(string title, IReadOnlyList<RDWebEndpoint> endpoints, ProgramJsonSchemas? schemas, bool dispatched)
    {
        var paths = new JsonObject();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in endpoints)
        {
            var pattern = RoutePatternFactory.Parse(endpoint.Route);
            var path = PathOf(pattern);
            if (paths[path] is not JsonObject item)
            {
                paths[path] = item = new JsonObject();
            }

            var signature = schemas?.SignatureOf(endpoint.ModuleName, endpoint.ProcedureName);
            item[endpoint.HttpMethod.ToLowerInvariant()] = OperationOf(endpoint, pattern, signature, NameOf(endpoint, names), dispatched);
        }

        var components = new JsonObject { [Problem] = ProblemSchema() };
        foreach (var (name, definition) in schemas?.Definitions ?? new Dictionary<string, JsonObject>())
        {
            components[name] = definition.DeepClone();
        }

        // a tag for each module, in the order of its first endpoint, described by the module's description.
        var tags = new JsonArray();
        foreach (var module in endpoints.DistinctBy(endpoint => endpoint.ModuleName, StringComparer.Ordinal))
        {
            var tag = new JsonObject { ["name"] = module.ModuleName };
            if (module.ControllerDescription is { } description)
            {
                tag["description"] = description;
            }

            tags.Add(tag);
        }

        Referenced(paths, components);
        return new JsonObject
        {
            ["openapi"] = "3.1.1",
            ["info"] = new JsonObject { ["title"] = title, ["version"] = "1" },
            ["tags"] = tags,
            ["paths"] = paths,
            ["components"] = new JsonObject { ["schemas"] = components },
        };
    }

    // the route as an OpenAPI path: each parameter written {name}, without its constraints, default or optional mark.
    private static string PathOf(RoutePattern pattern)
    {
        var path = new StringBuilder();
        foreach (var segment in pattern.PathSegments)
        {
            path.Append('/');
            foreach (var part in segment.Parts)
            {
                path.Append(part switch
                {
                    RoutePatternLiteralPart literal => literal.Content,
                    RoutePatternSeparatorPart separator => separator.Content,
                    RoutePatternParameterPart parameter => $"{{{parameter.Name}}}",
                    _ => string.Empty,
                });
            }
        }

        return path.Length == 0 ? "/" : path.ToString();
    }

    private static string NameOf(RDWebEndpoint endpoint, HashSet<string> names)
    {
        var name = $"{endpoint.ModuleName}_{endpoint.ProcedureName}";
        if (names.Add(name))
        {
            return name;
        }

        name = $"{name}_{endpoint.HttpMethod.ToLowerInvariant()}";
        var unique = name;
        for (var suffix = 2; !names.Add(unique); suffix++)
        {
            unique = $"{name}_{suffix}";
        }

        return unique;
    }

    private static JsonObject OperationOf(RDWebEndpoint endpoint, RoutePattern pattern, ProcedureJsonSchema? signature, string name, bool dispatched)
    {
        var parameters = new JsonArray();
        foreach (var routeParameter in pattern.Parameters)
        {
            // the kept machine's key, when the procedure has no parameter of its name, is a string.
            var schema = ParameterOf(signature, routeParameter.Name)?.Schema ?? (endpoint.Parameters.Any(Named(routeParameter.Name)) ? null : Typed("string"));
            parameters.Add(Parameter(routeParameter.Name, "path", required: true, schema));
        }

        // the body parameter binds from the query string too, when the request has no body: it is required in neither.
        var bound = endpoint.ContextParameters.Concat(endpoint.RouteParameters).ToList();
        foreach (var query in endpoint.Parameters.Where(parameter => !bound.Any(Named(parameter))))
        {
            var described = ParameterOf(signature, query);
            var required = described is not { IsOptional: true } && !Named(query)(endpoint.BodyParameter ?? string.Empty);
            parameters.Add(Parameter(query, "query", required, described?.Schema));
        }

        var operation = new JsonObject { ["operationId"] = name, ["tags"] = new JsonArray(endpoint.ModuleName) };
        if (endpoint.Description is { } description)
        {
            operation["summary"] = description;
        }

        if (parameters.Count > 0)
        {
            operation["parameters"] = parameters;
        }

        if (endpoint.BodyParameter is { } body)
        {
            var described = ParameterOf(signature, body);
            operation["requestBody"] = new JsonObject
            {
                ["required"] = false,
                ["content"] = Content(JsonContent, described?.Schema),
            };
        }

        operation["responses"] = ResponsesOf(endpoint, signature, dispatched);
        return operation;
    }

    private static JsonObject ResponsesOf(RDWebEndpoint endpoint, ProcedureJsonSchema? signature, bool dispatched)
    {
        var responses = new JsonObject();
        if (dispatched && endpoint.ReturnsResult)
        {
            responses["default"] = new JsonObject { ["description"] = RDWebResources.OpenApi_Result };
        }
        else if (endpoint.ReturnsValue)
        {
            responses["200"] = new JsonObject { ["description"] = RDWebResources.OpenApi_Value, ["content"] = Content(JsonContent, signature?.Value) };
        }

        // an End ends a kept machine, which is what the request asked for: 204, as a Sub's.
        if (!endpoint.ReturnsValue || endpoint.KeptMachineKey is not null)
        {
            responses["204"] = new JsonObject
            {
                ["description"] = endpoint.KeptMachineKey is null ? RDWebResources.OpenApi_Completed : RDWebResources.OpenApi_Ended,
            };
        }

        // a value the request binds may be one its parameter does not take, and a body may not be JSON.
        if (endpoint.Parameters.Except(endpoint.ContextParameters, StringComparer.OrdinalIgnoreCase).Any())
        {
            responses["400"] = ProblemResponse(RDWebResources.OpenApi_BadRequest);
        }

        if (endpoint.KeptMachineKey is not null)
        {
            responses[endpoint.MakesMachine ? "409" : "404"] = ProblemResponse(
                endpoint.MakesMachine ? RDWebResources.OpenApi_MachineAlreadyMade : RDWebResources.OpenApi_NoMachine);
        }

        // the host reads a body only for a body parameter, whatever the method (RDWebRequests).
        if (endpoint.BodyParameter is not null)
        {
            responses["415"] = ProblemResponse(RDWebResources.Request_BodyMustBeJson);
        }

        responses["500"] = ProblemResponse(RDWebResources.OpenApi_RuntimeError);
        responses["503"] = ProblemResponse(RDWebResources.OpenApi_Unavailable);
        return responses;
    }

    private static Func<string, bool> Named(string name) => candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase);

    private static ParameterJsonSchema? ParameterOf(ProcedureJsonSchema? signature, string name)
        => signature?.Parameters.FirstOrDefault(parameter => Named(name)(parameter.Name));

    private static JsonObject Parameter(string name, string location, bool required, JsonObject? schema)
    {
        var parameter = new JsonObject { ["name"] = name, ["in"] = location, ["required"] = required };
        if (schema is not null)
        {
            parameter["schema"] = schema.DeepClone();
        }

        return parameter;
    }

    private static JsonObject Content(string mediaType, JsonObject? schema)
        => new() { [mediaType] = schema is null ? new JsonObject() : new JsonObject { ["schema"] = schema.DeepClone() } };

    private static JsonObject ProblemResponse(string description)
        => new() { ["description"] = description, ["content"] = Content(ProblemContent, new JsonObject { ["$ref"] = SchemaPrefix + Problem }) };

    private static JsonObject Typed(string type) => new() { ["type"] = type };

    // RFC 9457 problem details, with the run-time error's number and code when it is one.
    private static JsonObject ProblemSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["type"] = Typed("string"),
            ["title"] = Typed("string"),
            ["status"] = Typed("integer"),
            ["detail"] = Typed("string"),
            ["errorNumber"] = Typed("integer"),
            ["errorCode"] = Typed("string"),
        },
    };

    // only the components the paths refer to, directly or through another component: a class that only the request's context or a parameter of no
    // endpoint reaches is not one of them.
    private static void Referenced(JsonObject paths, JsonObject components)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<JsonNode?>([paths]);
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case JsonObject value:
                    if (value["$ref"]?.GetValue<string>() is { } reference && reference.StartsWith(SchemaPrefix, StringComparison.Ordinal)
                        && used.Add(reference[SchemaPrefix.Length..]))
                    {
                        pending.Push(components[reference[SchemaPrefix.Length..]]);
                    }

                    foreach (var (_, child) in value)
                    {
                        pending.Push(child);
                    }

                    break;
                case JsonArray array:
                    foreach (var child in array)
                    {
                        pending.Push(child);
                    }

                    break;
            }
        }

        foreach (var name in components.Select(component => component.Key).Where(name => !used.Contains(name)).ToList())
        {
            components.Remove(name);
        }
    }
}
