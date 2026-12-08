using System.IO;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace UniversalServerSelector.Core;

/// <summary>
/// Blocks regions by adding outbound Windows Firewall rules for their server IPs.
/// When a game can't reach a region's servers it can't measure a ping there,
/// so matchmaking won't put you on servers in that region.
/// Rules are per game, and can apply to every program or only to the game's exe.
/// Every rule this app makes is in one firewall group, so it only ever touches its own rules.
/// </summary>
[SupportedOSPlatform("windows")]
public static class FirewallManager
{
    public const string Group = "Universal Server Selector";
    private const string NamePrefix = "Universal Server Selector - ";

    // Rules made before the rename (v0.4.x) were Deadlock's, in their own group.
    private const string LegacyGroup = "Deadlock Server Selector";
    private const string LegacyNamePrefix = "Deadlock Server Selector - ";

    // NET_FW_* constants from the Windows Firewall API.
    private const int DirectionOut = 2;
    private const int ActionBlock = 0;
    private const int ProtocolAny = 256;
    private const int ProtocolUdp = 17;
    private const int ProfilesAll = 0x7FFFFFFF;

    /// <summary>One of our rules: the IPs it blocks, the program it is limited to (null = all programs) and its protocol.</summary>
    public sealed record BlockRule(HashSet<string> Ips, string? Program, int Protocol);

    private static int ProtocolFor(GameInfo game) => game.BlockUdpOnly ? ProtocolUdp : ProtocolAny;

    /// <summary>True when a rule still blocks exactly what the region needs (same addresses, same protocol).</summary>
    public static bool RuleMatches(BlockRule rule, GameInfo game, Pop pop) =>
        rule.Protocol == ProtocolFor(game) && SameAddresses(rule.Ips, pop.RelayIps);

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static dynamic CreateCom(string progId) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(progId, throwOnError: true)!)!;

    private static string RuleName(string gameId, string code) => $"{NamePrefix}{gameId} - {code}";

    /// <summary>
    /// Which game and region one of our rules is for, or null if the rule isn't ours.
    /// Names: "Universal Server Selector - {game} - {code}"; older Deadlock rules were
    /// "Universal Server Selector - {code}" (v0.5.0 builds) and "Deadlock Server Selector - {code}".
    /// </summary>
    private static (string Game, string Code)? Parse(string? grouping, string? name)
    {
        if (name is null) return null;
        if (grouping == LegacyGroup && name.StartsWith(LegacyNamePrefix, StringComparison.Ordinal))
            return (Games.Deadlock.Id, name[LegacyNamePrefix.Length..]);
        if (grouping != Group || !name.StartsWith(NamePrefix, StringComparison.Ordinal))
            return null;

        var rest = name[NamePrefix.Length..];
        var split = rest.IndexOf(" - ", StringComparison.Ordinal);
        return split < 0 ? (Games.Deadlock.Id, rest) : (rest[..split], rest[(split + 3)..]);
    }

    /// <summary>Region code -> our rule for it, for one game.</summary>
    public static Dictionary<string, BlockRule> GetBlocked(string gameId)
    {
        var result = new Dictionary<string, BlockRule>(StringComparer.OrdinalIgnoreCase);
        dynamic policy = CreateCom("HNetCfg.FwPolicy2");
        foreach (dynamic rule in policy.Rules)
        {
            string? grouping = rule.Grouping;
            string? name = rule.Name;
            if (Parse(grouping, name) is not { } parsed || !parsed.Game.Equals(gameId, StringComparison.OrdinalIgnoreCase))
                continue;

            string? addresses = rule.RemoteAddresses;
            string? program = rule.ApplicationName;
            int protocol = rule.Protocol;
            result[parsed.Code] = new BlockRule(ParseAddresses(addresses), string.IsNullOrWhiteSpace(program) ? null : program, protocol);
        }
        return result;
    }

    /// <summary>
    /// Replaces one game's rules with one block rule per given region; other games' rules are left alone.
    /// With a program path the rules only apply to that program.
    /// </summary>
    public static void SetBlocked(GameInfo game, IEnumerable<Pop> regions, string? program)
    {
        dynamic policy = CreateCom("HNetCfg.FwPolicy2");
        RemoveRules(policy, game.Id);

        foreach (var pop in regions)
        {
            dynamic rule = CreateCom("HNetCfg.FWRule");
            rule.Name = RuleName(game.Id, pop.Code);
            rule.Description = $"Blocks {game.Name} servers in {pop.Description} so matchmaking skips this region. Remove it with Universal Server Selector (Unblock all).";
            rule.Grouping = Group;
            if (program is not null)
                rule.ApplicationName = program;
            rule.Protocol = ProtocolFor(game);
            rule.RemoteAddresses = string.Join(",", pop.RelayIps);
            rule.Direction = DirectionOut;
            rule.Action = ActionBlock;
            rule.Profiles = ProfilesAll;
            rule.Enabled = true;
            policy.Rules.Add(rule);
        }
    }

    /// <summary>True when two program paths (or "all programs" nulls) mean the same thing.</summary>
    public static bool SameProgram(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

        static string Normalize(string path)
        {
            try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)); }
            catch (Exception) { return path; }
        }
    }

    private static void RemoveRules(dynamic policy, string gameId)
    {
        var names = new List<string>();
        foreach (dynamic rule in policy.Rules)
        {
            string? grouping = rule.Grouping;
            string? name = rule.Name;
            if (Parse(grouping, name) is { } parsed && parsed.Game.Equals(gameId, StringComparison.OrdinalIgnoreCase))
                names.Add(name!);
        }

        // Remove takes a name and drops one matching rule per call, so duplicates are each removed.
        foreach (var name in names)
            policy.Rules.Remove(name);
    }

    /// <summary>True when a rule's addresses match a region's addresses (single IPs or CIDR ranges).</summary>
    public static bool SameAddresses(HashSet<string> ruleAddresses, IEnumerable<string> regionAddresses) =>
        ruleAddresses.SetEquals(regionAddresses.Select(NormalizeAddress));

    /// <summary>Windows stores "1.2.3.4/255.255.255.255,..."; normalise to plain IPs and CIDR ranges.</summary>
    private static HashSet<string> ParseAddresses(string? addresses)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(addresses))
            return set;

        foreach (var part in addresses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(NormalizeAddress(part));
        return set;
    }

    /// <summary>"1.2.3.4/32" and "1.2.3.4/255.255.255.255" become "1.2.3.4"; "1.2.3.0/255.255.255.0" becomes "1.2.3.0/24".</summary>
    private static string NormalizeAddress(string address)
    {
        var slash = address.IndexOf('/');
        if (slash < 0) return address;

        var ip = address[..slash];
        var suffix = address[(slash + 1)..];
        int prefix;
        // Check for a prefix length first: IPAddress.TryParse would read "24" as the address 0.0.0.24.
        if (int.TryParse(suffix, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out prefix))
        {
            if (prefix > 32) return address;
        }
        else if (System.Net.IPAddress.TryParse(suffix, out var mask) && mask.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bits = mask.GetAddressBytes().Aggregate(0u, (acc, b) => (acc << 8) | b);
            prefix = System.Numerics.BitOperations.PopCount(bits);
        }
        else
        {
            return address;
        }
        return prefix == 32 ? ip : $"{ip}/{prefix}";
    }
}
