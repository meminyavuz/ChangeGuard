namespace ChangeGuard.ApiGateway;

/// <summary>Serves the React app in src/Web. The Dockerfile puts its built files into wwwroot.</summary>
public static class WebApp
{
    private static readonly StaticFileOptions Files = new()
    {
        OnPrepareResponse = context =>
        {
            // The files in "assets" have a version in their name. index.html names the current ones.
            context.Context.Response.Headers.CacheControl = context.Context.Request.Path.StartsWithSegments("/assets")
                ? "public, max-age=31536000, immutable"
                : "no-cache";
        }
    };

    public static void UseWebAppFiles(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            // The browser only runs scripts from this address, so injected text cannot run as code.
            headers.ContentSecurityPolicy =
                "default-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'; object-src 'none'";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            return next(context);
        });
        app.UseStaticFiles(Files);
    }

    /// <summary>Every address that nothing else answers opens the app, which knows its own pages.</summary>
    public static void MapWebAppPages(this WebApplication app)
    {
        app.MapFallbackToFile("index.html", Files).AllowAnonymous();
        // A program that asks for a wrong address must not get a web page.
        app.MapFallback("/api/{**rest}", () => Results.NotFound());
        app.MapFallback("/.well-known/{**rest}", () => Results.NotFound());
    }
}
