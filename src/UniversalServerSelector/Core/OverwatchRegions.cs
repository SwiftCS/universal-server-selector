using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace UniversalServerSelector.Core;

/// <summary>
/// Overwatch server regions. Blizzard doesn't publish a server list, so each region is built from:
/// <list type="bullet">
/// <item>Google Cloud's and AWS's official per-region IP lists (downloaded live, cached for offline use), and</item>
/// <item>Blizzard's own data center ranges (AS57976) whose city is identified in public routing data.</item>
/// </list>
/// Only ranges tied to a known city are used, so Battle.net services (login, matchmaking) aren't caught.
/// </summary>
public static class OverwatchRegions
{
    private const string GoogleCloudUrl = "https://www.gstatic.com/ipranges/cloud.json";
    private const string AwsUrl = "https://ip-ranges.amazonaws.com/ip-ranges.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniversalServerSelector");

    /// <param name="Code">Short id (also the firewall rule name); Overwatch's own data center code where known.</param>
    /// <param name="Description">"City (Country)"; the country decides the continent group.</param>
    private sealed record RegionDef(
        string Code,
        string Description,
        double Longitude,
        double Latitude,
        string[] GoogleCloud,
        string[] Aws,
        string[] Blizzard,
        string[] Ping);

    // Blizzard (AS57976) ranges. Europe and US ranges were placed by traceroute on 2026-12-08: the last Blizzard
    // router names its site (eqam3 Amsterdam, eqld5 London, cqch4 Chicago, swlv10 Las Vegas, eqla1 Los Angeles).
    // Asian ranges all enter Blizzard's network in Seoul, so they keep their RIPEstat city (checked 2026-12-01).
    // Ping targets are addresses that answered ping on 2026-12-08; cloud regions use addresses in the region's own ranges.
    private static readonly RegionDef[] Definitions =
    {
        // Middle East
        new("gmec1", "Doha (Qatar)", 51.53, 25.29, new[] { "me-central1" }, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "34.1.32.1", "34.157.252.1" }),
        new("gmec2", "Dammam (Saudi Arabia)", 50.10, 26.43, new[] { "me-central2" }, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "35.252.32.0", "8.228.192.0" }),
        // No Bahrain region: Overwatch's Bahrain server (MES1) was retired, and AWS me-south-1 has been down since March 2026.

        // Europe
        // 66.40.191.0/24 (Amsterdam) is never blocked: it hosts Overwatch's login/lobby (TCP 3724).
        // 66.40.184.0/24 is in London; it stays with Amsterdam so it's grouped with Europe.
        // There's no Paris region: its old range (37.244.33.0/24) isn't announced anywhere since 2026-11-18,
        // and its other range (5.42.176.0/23) traces to Amsterdam.
        new("ams1", "Amsterdam (Netherlands)", 4.90, 52.37, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "24.105.54.0/24", "37.244.14.0/24", "37.244.24.0/24", "37.244.54.0/24", "5.42.176.0/23", "66.40.180.0/22", "66.40.186.0/24", "66.40.184.0/24" },
            new[] { "24.105.54.10", "37.244.54.10", "5.42.176.10" }),
        new("gen1", "Hamina (Finland)", 27.20, 60.57, new[] { "europe-north1" }, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "34.88.0.0", "34.88.128.1" }),

        // North America
        new("lax1", "Los Angeles (California)", -118.24, 34.05, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "137.221.68.0/24", "37.244.38.0/24" },
            new[] { "137.221.68.1", "37.244.38.1" }),
        new("las1", "Las Vegas (Nevada)", -115.14, 36.17, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "66.40.185.0/24", "66.40.188.0/23", "66.40.190.0/24" },
            new[] { "66.40.190.11", "66.40.188.11" }),
        new("guw", "Oregon and Los Angeles (US West)", -120.50, 44.00, new[] { "us-west1", "us-west2" }, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "34.82.0.1", "136.66.0.0" }),
        new("ord1", "Chicago (Illinois)", -87.63, 41.88, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "37.244.36.0/23", "37.244.23.0/24", "66.40.176.0/22", "66.40.187.0/24" },
            new[] { "37.244.36.10", "37.244.23.1" }),

        // South America
        new("gbr1", "Sao Paulo (Brazil)", -46.63, -23.55, new[] { "southamerica-east1" }, Array.Empty<string>(), Array.Empty<string>(),
            new[] { "34.95.128.1", "34.39.128.1" }),

        // Asia
        new("gtk1", "Tokyo (Japan)", 139.69, 35.69, new[] { "asia-northeast1" }, Array.Empty<string>(),
            new[] { "59.153.40.0/24", "59.153.42.0/23" },
            new[] { "34.146.0.1", "35.213.64.0" }),
        new("gsg1", "Singapore", 103.82, 1.35, new[] { "asia-southeast1" }, Array.Empty<string>(),
            new[] { "103.4.114.0/24", "103.4.115.0/24", "202.9.66.0/23" },
            new[] { "34.142.128.1", "35.240.128.1" }),
        new("icn1", "Seoul (South Korea)", 126.98, 37.57, new[] { "asia-northeast3" }, Array.Empty<string>(),
            new[] { "117.52.34.0/23", "117.52.6.0/24", "37.244.52.0/23", "37.244.55.0/24", "59.153.41.0/24" },
            new[] { "34.47.96.0", "34.64.224.0" }),
        new("tpe1", "Taipei (Taiwan)", 121.56, 25.03, new[] { "asia-east1" }, Array.Empty<string>(),
            new[] { "5.42.160.0/22", "5.42.164.0/22" },
            new[] { "35.201.128.0", "35.194.128.0" }),

        // Oceania
        new("syd", "Sydney (Australia)", 151.21, -33.87, new[] { "australia-southeast1" }, new[] { "ap-southeast-2" },
            new[] { "37.244.40.0/22" },
            new[] { "34.40.128.0", "34.151.64.0" }),
    };

    /// <summary>Builds the region list. Uses cached cloud lists if they can't be downloaded (CachedAt is then set).</summary>
    public static async Task<SdrConfigClient.LoadResult> LoadAsync(CancellationToken ct = default)
    {
        var googleTask = FetchAsync(GoogleCloudUrl, "google-cloud-ranges.json", ct);
        var awsTask = FetchAsync(AwsUrl, "aws-ranges.json", ct);
        var google = await googleTask;
        var aws = await awsTask;

        var googleRanges = google.Json is null ? new() : ParseGoogleCloud(google.Json);
        var awsRanges = aws.Json is null ? new() : ParseAws(aws.Json);
        if (google.Json is null && aws.Json is null)
            throw new InvalidDataException("Couldn't download the Google Cloud or AWS IP lists, and there's no saved copy.");

        var pops = new List<Pop>();
        foreach (var def in Definitions)
        {
            var addresses = new List<string>();
            var providers = new List<string>();
            if (def.Blizzard.Length > 0)
            {
                addresses.AddRange(def.Blizzard);
                providers.Add("Blizzard");
            }
            var fromGoogle = def.GoogleCloud.SelectMany(s => googleRanges.TryGetValue(s, out var r) ? r : new List<string>()).ToList();
            if (fromGoogle.Count > 0)
            {
                addresses.AddRange(fromGoogle);
                providers.Add("Google Cloud");
            }
            var fromAws = def.Aws.SelectMany(s => awsRanges.TryGetValue(s, out var r) ? r : new List<string>()).ToList();
            if (fromAws.Count > 0)
            {
                addresses.AddRange(fromAws);
                providers.Add("AWS");
            }

            addresses = addresses.Where(IsPlainIpv4Range).Distinct().ToList();
            if (addresses.Count == 0) continue;

            var ranges = addresses.Count == 1 ? "1 IP range" : $"{addresses.Count} IP ranges";
            pops.Add(new Pop(def.Code, def.Description, def.Longitude, def.Latitude, Array.Empty<string>(), addresses)
            {
                PingTargets = def.Ping,
                Detail = $"{string.Join(" + ", providers)}, {ranges}",
            });
        }

        DateTime? cachedAt = new[] { google.CachedAt, aws.CachedAt }.Where(d => d is not null).Min();
        return new SdrConfigClient.LoadResult(pops, cachedAt);
    }

    private static async Task<(string? Json, DateTime? CachedAt)> FetchAsync(string url, string cacheName, CancellationToken ct)
    {
        var cache = Path.Combine(CacheFolder, cacheName);
        try
        {
            var json = await Http.GetStringAsync(url, ct);
            using (JsonDocument.Parse(json)) { } // must be valid JSON before it replaces the cache
            Directory.CreateDirectory(CacheFolder);
            await File.WriteAllTextAsync(cache, json, ct);
            return (json, null);
        }
        catch (Exception) when (File.Exists(cache))
        {
            return (await File.ReadAllTextAsync(cache, ct), File.GetLastWriteTime(cache));
        }
        catch (Exception)
        {
            return (null, null);
        }
    }

    /// <summary>Google Cloud cloud.json: scope (region) -> IPv4 ranges.</summary>
    private static Dictionary<string, List<string>> ParseGoogleCloud(string json)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("prefixes", out var prefixes)) return result;
        foreach (var p in prefixes.EnumerateArray())
        {
            if (!p.TryGetProperty("scope", out var scope) || !p.TryGetProperty("ipv4Prefix", out var v4)) continue;
            if (scope.GetString() is not { } s || v4.GetString() is not { } range) continue;
            (result.TryGetValue(s, out var list) ? list : result[s] = new List<string>()).Add(range);
        }
        return result;
    }

    /// <summary>AWS ip-ranges.json: region -> EC2 IPv4 ranges.</summary>
    private static Dictionary<string, List<string>> ParseAws(string json)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("prefixes", out var prefixes)) return result;
        foreach (var p in prefixes.EnumerateArray())
        {
            if (p.GetProperty("service").GetString() != "EC2") continue;
            if (p.GetProperty("region").GetString() is not { } region || p.GetProperty("ip_prefix").GetString() is not { } range) continue;
            (result.TryGetValue(region, out var list) ? list : result[region] = new List<string>()).Add(range);
        }
        return result;
    }

    /// <summary>Only "a.b.c.d/n" IPv4 ranges with n from 8 to 32 go into firewall rules.</summary>
    private static bool IsPlainIpv4Range(string value)
    {
        var slash = value.IndexOf('/');
        if (slash <= 0) return false;
        return IPAddress.TryParse(value[..slash], out var ip)
               && ip.AddressFamily == AddressFamily.InterNetwork
               && int.TryParse(value[(slash + 1)..], out var prefix)
               && prefix is >= 8 and <= 32;
    }
}
