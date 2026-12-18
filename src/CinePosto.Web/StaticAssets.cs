using System.Security.Cryptography;
using System.Text;

namespace CinePosto.Web;

/// <summary>
/// The version of the files of the site (styles, scripts, fonts, images), so that browsers and Cloudflare may keep them
/// for a year: <c>/v/{version}/css/base.css</c> is <c>/css/base.css</c> as it is in this version. The version is computed
/// from the files themselves, so every copy of the site gives the same one, and any change of a file gives a new one.
/// The scripts import each other by relative addresses, so they stay in the same version without knowing it.
/// </summary>
public sealed class StaticAssets
{
    /// <summary>How long a file of the current version may be kept: a year, and it never changes.</summary>
    public const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    /// <summary>The first segment of a versioned address.</summary>
    public const string Segment = "/v";

    private const string VersionedKey = "cp-versioned";
    private const string CurrentKey = "cp-current-version";

    public StaticAssets(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        Version = version;
        Prefix = $"{Segment}/{version}";
    }

    /// <summary>The version: the first 12 characters of a SHA-256 of the files.</summary>
    public string Version { get; }

    /// <summary><c>/v/{version}</c>.</summary>
    public string Prefix { get; }

    /// <summary>The versioned address of a file of the site, from its address (<c>/css/base.css</c>).</summary>
    public string Url(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path[0] != '/')
        {
            throw new ArgumentException("The address of a file starts with a slash.", nameof(path));
        }

        return Prefix + path;
    }

    /// <summary>
    /// The version of the files under <paramref name="root"/>: their paths and bytes, in order. The tests of the scripts
    /// (<c>tests/</c>) are not part of the site.
    /// </summary>
    public static StaticAssets FromFolder(string root)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        IEnumerable<string> files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.StartsWith("tests/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        foreach (string file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file + "\n"));
            hash.AppendData(File.ReadAllBytes(Path.Combine(root, file)));
        }

        return new StaticAssets(Convert.ToHexStringLower(hash.GetHashAndReset())[..12]);
    }

    /// <summary>
    /// Takes <c>/v/{version}</c> off the address, so that the static files serve the file itself. A file of an older
    /// version (a page kept from before a release) gets the current file, but not for a year.
    /// </summary>
    internal void Strip(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(Segment, StringComparison.Ordinal, out PathString rest) || !rest.HasValue)
        {
            return;
        }

        string remaining = rest.Value!;
        int slash = remaining.IndexOf('/', 1);
        if (slash < 0)
        {
            return;
        }

        context.Items[VersionedKey] = true;
        if (string.Equals(remaining[1..slash], Version, StringComparison.Ordinal))
        {
            context.Items[CurrentKey] = true;
        }

        context.Request.Path = new PathString(remaining[slash..]);
    }

    /// <summary>The Cache-Control of a static file: a year for the current version, else checked on every load.</summary>
    internal static string CacheControlOf(HttpContext context) =>
        context.Items.ContainsKey(CurrentKey) ? ImmutableCacheControl : "no-cache";

    /// <summary>True for a versioned address: only files are served there, never a page.</summary>
    internal static bool IsVersioned(HttpContext context) => context.Items.ContainsKey(VersionedKey);
}
