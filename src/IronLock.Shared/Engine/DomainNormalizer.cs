using System.Text.RegularExpressions;

namespace IronLock.Shared;

public static partial class DomainNormalizer
{
    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{1,62}$")]
    private static partial Regex Host();
    [GeneratedRegex(@"^[^/:]+:[0-9]{1,5}(?:/|$)")]
    private static partial Regex HostWithPort();
    public static string Normalize(string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        string s = input.Trim();
        if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s[8..];
        else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s[7..];
        if (s.StartsWith("*.")) s = s[2..];
        if (s.EndsWith('*')) s = s[..^1];
        if (s.Length > 512 || s.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) ||
            s.IndexOfAny(['#', '?', '\\', '@', '*']) >= 0 ||
            (s.Contains(':') && !HostWithPort().IsMatch(s)) ||
            !Uri.TryCreate("https://" + s, UriKind.Absolute, out var uri) ||
            (s.Contains(':') && uri.Port <= 0) ||
            !Host().IsMatch(uri.IdnHost) || uri.IdnHost.Length > 253 ||
            uri.IdnHost.EndsWith(".localhost") || uri.AbsolutePath.Contains('@'))
            throw new ArgumentException("Enter a domain or path like reddit.com/r/all, without query parameters.");
        var path = uri.AbsolutePath.TrimEnd('/');
        if (s.Contains('/') && s[(s.IndexOf('/') + 1)..].Trim('/').Length > 0 && path == "")
            throw new ArgumentException("This path would block the entire site.");
        return uri.IdnHost + path;
    }

    // Both values use canonical host + path syntax. Paths are case-sensitive prefixes.
    public static bool Matches(string rule, string address)
    {
        var r = rule.Split('/', 2);
        var a = address.Split('/', 2);
        return (a[0] == r[0] || a[0].EndsWith("." + r[0], StringComparison.Ordinal)) &&
               (r.Length == 1 || (a.Length == 2 && a[1].StartsWith(r[1], StringComparison.Ordinal)));
    }

    public static string Firefox(string rule) => rule == "*" ? "*://*/*" :
        "*://*." + rule + (rule.Contains('/') ? "*" : "/*");

    public static string? Suggest(string rule)
    {
        var key = rule.Trim().ToLowerInvariant();
        if (key.StartsWith("https://", StringComparison.Ordinal)) key = key[8..];
        else if (key.StartsWith("http://", StringComparison.Ordinal)) key = key[7..];
        var host = key.Split('/', '?', '#')[0];
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            var bare = host[4..];
            if (bare.Contains('.')) return bare;
        }
        return host switch
        {
            "twitter.com" => "x.com",
            "x.com" => "twitter.com",
            "telegram.org" => "t.me",
            "instagram.com" => "instagr.am",
            "whatsapp.com" => "wa.me",
            _ => null
        };
    }
}

public sealed record EnforcementPlan(AppRule[] Apps, string[] Block, string[] Allow, string[] Hosts)
{
    public static EnforcementPlan From(IEnumerable<BlockProfile> source)
    {
        var profiles = source.ToArray();
        var sites = profiles.SelectMany(p => p.Sites).Distinct().ToArray();
        var allow = profiles.SelectMany(p => p.Exceptions).Distinct()
            .Where(e => !profiles.Any(p => p.Blocks(e))).ToArray();
        var blocks = profiles.Any(p => p.Study) ? sites.Prepend("*").ToArray() : sites;
        if (blocks.Length > 1000 || allow.Length > 1000)
            throw new ArgumentException("Browser policies accept up to 1,000 rules. Reduce the list.");
        string[] prefixes = ["", "www.", "m.", "mobile.", "api.", "web.", "old.", "new.", "sh.",
            "music.", "studio.", "pro.", "vm.", "vt.", "webk.", "webz.", "chat.", "jobs.", "smile."];
        var allowHosts = allow.Select(e => e.Split('/')[0]).Distinct().ToArray();
        var hosts = sites.Where(s => !s.Contains('/'))
            .SelectMany(s => s.StartsWith("www.", StringComparison.Ordinal) ? [s] : prefixes.Select(prefix => prefix + s))
            .Where(h => h.Length <= 253 && !allowHosts.Any(eHost => DomainNormalizer.Matches(eHost, h)))
            .Distinct().Order(StringComparer.Ordinal).ToArray();
        return new(profiles.SelectMany(p => p.Apps).Distinct().ToArray(), blocks, allow, hosts);
    }
}
