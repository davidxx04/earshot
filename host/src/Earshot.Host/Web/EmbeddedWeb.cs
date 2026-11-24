using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;

namespace Earshot.Host.Web;

/// <summary>Serves a web app that was embedded in the exe when it was built.</summary>
internal sealed class EmbeddedWeb
{
    private const string MissingPage = "<!doctype html><title>Earshot</title><p>The web app is not included in this build. Run scripts/build.ps1.</p>";
    private static readonly FileExtensionContentTypeProvider ContentTypes = new() { Mappings = { [".webmanifest"] = "application/manifest+json" } };

    private readonly Dictionary<string, File> _files = new(StringComparer.Ordinal);

    /// <param name="prefix">"app" or "admin".</param>
    public EmbeddedWeb(string prefix)
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix + "/", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            var path = name[prefix.Length..].Replace('\\', '/');
            var type = ContentTypes.TryGetContentType(path, out var known) ? known : "application/octet-stream";
            _files[path] = new File(content, type, $"\"{Convert.ToHexString(SHA256.HashData(content), 0, 8)}\"");
        }
    }

    public bool IsEmpty => _files.Count == 0;

    /// <summary>Serves the file at a path, or the main page if the path is one of the app.</summary>
    public async Task<bool> TryServeAsync(HttpContext context, params string[] pages)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            return false;
        }
        var path = context.Request.Path.Value ?? "/";
        var isPage = pages.Contains(path);
        if (IsEmpty && isPage)
        {
            context.Response.ContentType = "text/html";
            await context.Response.WriteAsync(MissingPage);
            return true;
        }
        if (!_files.TryGetValue(isPage ? "/index.html" : path, out var file))
        {
            return false;
        }

        // Vite puts a hash in the name of everything under /assets, so those files never change.
        context.Response.Headers.CacheControl = path.StartsWith("/assets/", StringComparison.Ordinal) ? "public, max-age=31536000, immutable" : "no-cache";
        context.Response.Headers.ETag = file.ETag;
        if (context.Request.Headers.IfNoneMatch == file.ETag)
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return true;
        }
        context.Response.ContentType = file.ContentType;
        context.Response.ContentLength = file.Content.Length;
        if (HttpMethods.IsGet(context.Request.Method))
        {
            await context.Response.Body.WriteAsync(file.Content);
        }
        return true;
    }

    private sealed record File(byte[] Content, string ContentType, string ETag);
}
