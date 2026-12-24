using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;
using System.Globalization;

namespace RDCore.Web.Hosting;

// how the host serves the files of its web root, as its section RDWeb:StaticFiles says: whether an address finds its .html file and an address that matches
// nothing is answered with a page, and the folder whose files never change once published. Without the section, ASP.NET Core's defaults.
internal sealed record class RDWebStaticFiles(bool HtmlPages, PathString ImmutableFolder)
{
    public const string Section = "RDWeb:StaticFiles";

    private const string NotFoundPage = "/404.html";
    private const string Revalidated = "no-cache";
    private const string Immutable = "max-age=31536000, immutable";

    private static readonly MediaTypeHeaderValue Html = new("text/html");

    public static RDWebStaticFiles Read(IConfiguration configuration)
    {
        const string folderKey = $"{Section}:{nameof(ImmutableFolder)}";
        var htmlPages = configuration.GetValue<bool>($"{Section}:{nameof(HtmlPages)}");
        if (configuration[folderKey] is not { Length: > 0 } written)
        {
            return new RDWebStaticFiles(htmlPages, default);
        }

        // every page would be kept for a year, and no visitor would see a change.
        var folder = written.Trim('/');
        return folder.Length > 0 ? new RDWebStaticFiles(htmlPages, new PathString($"/{folder}"))
            : throw new RDWebStartupException(
                string.Format(CultureInfo.CurrentUICulture, RDWebResources.Hosting_ImmutableFolderIsTheRoot, folderKey, written));
    }

    // /about is about.html, at the same address: before the default files, since a page wins over a folder of its name, and before routing, since a file wins
    // over a route. The path only gets .html added, and the file provider of every other file looks it up.
    public void UsePages(IApplicationBuilder app, IFileProvider files)
    {
        if (!HtmlPages)
        {
            return;
        }

        app.Use((context, next) =>
        {
            var request = context.Request;
            if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                && request.Path.Value is { Length: > 0 } path && !path.EndsWith('/')
                && files.GetFileInfo($"{path}.html").Exists && !files.GetFileInfo(path).Exists)
            {
                request.Path = new PathString($"{path}.html");
            }

            return next(context);
        });
    }

    // the options of the static files; none without an immutable folder, whose files alone are kept: a browser asks for any other again.
    // An error answer of one of them, a 412 or a 416, is not kept.
    public StaticFileOptions? Options() => !ImmutableFolder.HasValue ? null : new StaticFileOptions
    {
        OnPrepareResponse = file => file.Context.Response.Headers.CacheControl
            = file.Context.Response.StatusCode < StatusCodes.Status400BadRequest && file.Context.Request.Path.StartsWithSegments(ImmutableFolder) ? Immutable
                : Revalidated,
    };

    // the last step before the endpoints: a request that no route matched is a 404 with the site's page for a browser that opens an address, and with
    // problem details for anything else. The test is the endpoint, never the status: what a route answers is not replaced.
    public void UseNotFoundPage(IApplicationBuilder app, IFileProvider files)
    {
        if (HtmlPages)
        {
            app.Use((context, next) => context.GetEndpoint() is null ? AnswerNotFoundAsync(context, files) : next(context));
        }
    }

    private static async Task AnswerNotFoundAsync(HttpContext context, IFileProvider files)
    {
        var response = context.Response;
        response.StatusCode = StatusCodes.Status404NotFound;
        response.Headers.CacheControl = Revalidated;
        if (!context.Request.GetTypedHeaders().Accept.Any(each => each.IsSubsetOf(Html)))
        {
            await Results.Problem(statusCode: StatusCodes.Status404NotFound).ExecuteAsync(context);
            return;
        }

        var page = files.GetFileInfo(NotFoundPage);
        if (!page.Exists)
        {
            return;
        }

        response.ContentType = "text/html";
        response.ContentLength = page.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await response.SendFileAsync(page, 0, page.Length, context.RequestAborted);
        }
    }
}
