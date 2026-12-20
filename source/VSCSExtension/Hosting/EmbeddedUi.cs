using System.IO;
using System.Reflection;

namespace VSCSExtension.Hosting;

/// <summary>
/// The web UI's files, which the build embeds into the assembly as resources named "ui/&lt;path&gt;".
/// </summary>
sealed class EmbeddedUi
{
    const string Prefix = "ui/";

    static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".webmanifest"] = "application/manifest+json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".ico"] = "image/x-icon",
        [".ttf"] = "font/ttf",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".wav"] = "audio/wav",
        [".mp3"] = "audio/mpeg",
    };

    readonly Assembly _assembly;

    // URL path (without the leading slash) -> resource name
    readonly Dictionary<string, string> _resources = new(StringComparer.OrdinalIgnoreCase);

    public EmbeddedUi(Assembly assembly)
    {
        _assembly = assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            // MSBuild's %(RecursiveDir) uses backslashes
            var path = name.Replace('\\', '/');
            if (path.StartsWith(Prefix, StringComparison.Ordinal))
            {
                _resources[path.Substring(Prefix.Length)] = name;
            }
        }
    }

    /// <summary>False if the assembly was built without the UI. Only the Fallout build embeds it.</summary>
    public bool HasIndex => _resources.ContainsKey("index.html");

    /// <summary>
    /// Finds the file for a URL path. A path without a file extension that is not a file gets index.html, so that
    /// the UI's own routes work when the page is reloaded.
    /// </summary>
    public bool TryGet(string urlPath, out Stream content, out string contentType, out bool immutable)
    {
        var path = urlPath.TrimStart('/');
        if (path.Length == 0 || (!_resources.ContainsKey(path) && Path.GetExtension(path).Length == 0))
        {
            path = "index.html";
        }

        content = Stream.Null;
        contentType = "application/octet-stream";
        // Vite puts a hash of the content in the names of the files in assets/
        immutable = path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase);

        if (!_resources.TryGetValue(path, out var name))
        {
            return false;
        }
        
        var stream = _assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return false;
        }

        content = stream;
        if (ContentTypes.TryGetValue(Path.GetExtension(path), out var type))
        {
            contentType = type;
        }
        
        return true;
    }
}
