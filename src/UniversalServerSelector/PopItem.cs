using System.ComponentModel;
using System.Runtime.CompilerServices;
using UniversalServerSelector.Core;

namespace UniversalServerSelector;

/// <summary>One region card: what the firewall has now, and what the user wants.</summary>
public sealed class PopItem : INotifyPropertyChanged
{
    private bool _allowed = true;
    private bool _pinged;
    private long? _ping;
    private bool _blockedNow;
    private bool _stale;

    public PopItem(Pop pop)
    {
        Pop = pop;
        var desc = pop.Description.Trim();
        var open = desc.LastIndexOf('(');
        var close = desc.LastIndexOf(')');
        if (open > 0 && close > open)
        {
            Title = desc[..open].Trim();
            Country = desc[(open + 1)..close].Trim();
        }
        else
        {
            Title = desc;
            Country = "";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Pop Pop { get; }
    public string Title { get; }
    public string Country { get; }
    public string Code => Pop.Code.ToUpperInvariant();
    public string RegionName => RegionCatalog.DisplayName(Pop.ServerRegion);
    public int RegionOrder => (int)Pop.ServerRegion;
    public string AccessibleName => $"Allow {Pop.Description}";

    public string Subtitle
    {
        get
        {
            var place = Country.Length > 0 ? Country : RegionName;
            var detail = Pop.Detail ?? (Pop.RelayIps.Count == 1 ? "1 relay" : $"{Pop.RelayIps.Count} relays");
            return $"{place}  ·  {detail}";
        }
    }

    /// <summary>The user's choice: true means matchmaking may use this region.</summary>
    public bool Allowed
    {
        get => _allowed;
        set
        {
            if (_allowed == value) return;
            _allowed = value;
            Notify();
            NotifyState();
        }
    }

    public bool BlockedNow => _blockedNow;

    /// <summary>The firewall differs from the user's choice, so Apply would change it.</summary>
    public bool IsPending => !Allowed != _blockedNow || (_blockedNow && _stale && !Allowed);

    public void SetFirewallState(bool blocked, bool stale)
    {
        _blockedNow = blocked;
        _stale = blocked && stale;
        Notify(nameof(BlockedNow));
        NotifyState();
    }

    /// <summary>"blocked", "outdated", "pending" or "" for the little pill on the card.</summary>
    public string TagKind =>
        _stale && !Allowed ? "outdated" // still blocked, but the rule is out of date: Apply refreshes it
        : IsPending ? "pending"
        : _stale ? "outdated"
        : _blockedNow ? "blocked"
        : "";

    public string TagText => TagKind switch
    {
        "pending" => Allowed ? "WILL UNBLOCK" : "WILL BLOCK",
        "outdated" => "NEEDS APPLY",
        "blocked" => "BLOCKED",
        _ => "",
    };

    public void SetPing(long? ms)
    {
        _pinged = true;
        _ping = ms;
        Notify(nameof(PingText));
        Notify(nameof(PingLevel));
        Notify(nameof(PingSort));
    }

    public void ClearPing()
    {
        _pinged = false;
        _ping = null;
        Notify(nameof(PingText));
        Notify(nameof(PingLevel));
        Notify(nameof(PingSort));
    }

    // "n/a" when the region has nothing to ping (some cloud regions); "no reply" when its hosts didn't answer.
    public string PingText => !_pinged ? "..." : _ping is { } ms ? $"{ms} ms" : Pop.PingHosts.Count == 0 ? "n/a" : "no reply";

    /// <summary>"good", "ok", "bad" or "none", used for the ping colour.</summary>
    public string PingLevel => !_pinged || _ping is null ? "none" : _ping < 80 ? "good" : _ping < 150 ? "ok" : "bad";

    public long PingSort => _ping ?? 99_999;

    private void NotifyState()
    {
        Notify(nameof(IsPending));
        Notify(nameof(TagKind));
        Notify(nameof(TagText));
    }

    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A row in the sidebar: "All regions" or one continent.</summary>
public sealed class RegionFilter : INotifyPropertyChanged
{
    private string _countText = "";

    public RegionFilter(string name, ServerRegion? region)
    {
        Name = name;
        Region = region;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public ServerRegion? Region { get; }
    public bool IsAll => Region is null;

    /// <summary>Two-letter badge shown in the sidebar (and alone when it is collapsed).</summary>
    public string Short => Region switch
    {
        ServerRegion.Europe => "EU",
        ServerRegion.MiddleEast => "ME",
        ServerRegion.Africa => "AF",
        ServerRegion.Asia => "AS",
        ServerRegion.Oceania => "OC",
        ServerRegion.NorthAmerica => "NA",
        ServerRegion.SouthAmerica => "SA",
        _ => "",
    };

    public string CountText
    {
        get => _countText;
        set
        {
            if (_countText == value) return;
            _countText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CountText)));
        }
    }
}
