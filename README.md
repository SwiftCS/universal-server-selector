# Universal Server Selector

![Universal Server Selector](assets/banner.png)

**A server selector for games that don't have a region select.**

Some games pick your server region for you, with no setting to change it. Universal Server Selector is a free, open-source Windows app that lets you choose, for example **Europe only** so you stop landing on Middle East servers.

## Supported games

| Game | Status |
|---|---|
| **Deadlock** | Supported |
| **Counter-Strike 2** | Supported |
| **Overwatch** | Supported |

> Formerly **Deadlock Server Selector**. Old links to this repository redirect here.

> Not affiliated with or endorsed by Valve or Blizzard. Deadlock, Counter-Strike and Steam are trademarks of Valve Corporation. Overwatch is a trademark of Blizzard Entertainment.

## Features

- **Several games, one app.** Switch games with the tabs at the top of the Servers page. Each game has its own regions, its own blocks and its own settings, and applying one game never touches another game's rules.
- **Only affects that game.** By default each game's blocks apply to that game's exe only (for example `cs2.exe`), found automatically in your Steam libraries. Your other games and apps keep every region. You can switch a game to blocking for all programs in **Settings**.
- **Every region, live.** Region lists come straight from Steam, so new regions show up on their own, grouped by continent.
- **Live pings.** Each region shows a colour-coded ping (green, yellow, red), closest first.
- **One switch per region.** Switch off what you don't want, click **Apply**, done.
- **Presets.** The **More** panel has "play only in" presets for Europe, North America, South America, Asia, Oceania, Middle East and Africa, plus **Block Middle East** and **Allow all**.
- **Shows what's pending.** Cards you've changed are tagged **WILL BLOCK** / **WILL UNBLOCK** until you apply. Blocked regions show a red **BLOCKED** tag.
- **Dark, compact UI** with its own art-deco logo, a sidebar that starts as a slim icon strip and slides open (**Ctrl+B**), continent filters, search, an animated intro (click to skip; turned off when Windows animation effects are off), Settings and Credits pages.
- **Knows when a game is running** and tells you to restart it after applying.
- **Safe to undo.** **Unblock all** removes every rule the app made for that game. It never touches other firewall rules.
- **Updates itself.** Checks for a new release on start and can install it for you.

## Download

Get the latest version from the [**Releases**](https://github.com/SwiftCS/universal-server-selector/releases/latest) page:

- **`UniversalServerSelector-vX.Y.Z-win-x64.zip`** (recommended): works on any Windows 10/11 PC, nothing else to install.
- `UniversalServerSelector-vX.Y.Z-win-x64-lite.zip`: much smaller, needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0).
- **Source code** (zip / tar.gz) is attached to every release too.

Unzip and run `UniversalServerSelector.exe`. The exe isn't code-signed yet, so if Windows SmartScreen appears, click **More info > Run anyway**.

**Updates:** the app checks for a new release when it starts. If there is one, a bar at the top offers **Update now** (downloads it, checks its SHA-256, swaps the exe and restarts) or **What's new**. You can turn this off or check by hand in **Settings**.

## How it works

Deadlock and Counter-Strike 2 connect through Valve's **Steam Datagram Relay** network. Every region (Frankfurt, Dubai, Hong Kong, ...) has a set of relay IPs, and Steam publishes the list for each game (`GetSDRConfig`, app id `1422450` for Deadlock and `730` for CS2).

The app downloads that list, pings every region, and adds an **outbound Windows Firewall block rule** for each region you switch off. With **Only affect this game** on, each rule is limited to the game's exe. When the game can't reach a region's servers it can't get a ping there, so matchmaking leaves that region out.

### Overwatch

Overwatch isn't on Steam's relay network, and Blizzard doesn't publish a server list. Its servers run in Blizzard's own data centers and in Google Cloud and AWS regions, so each Overwatch region in the app is built from:

- **Google Cloud's and AWS's official IP lists** for that region (`cloud.json` and `ip-ranges.json`), downloaded live like the Steam lists and saved for offline use, and
- **Blizzard's own data center ranges** (network AS57976) whose city is identified in public routing data.

Only ranges tied to a known city are used, and Overwatch rules block **UDP only** (match traffic). Login, lobby and Battle.net use TCP, so they keep working even where Blizzard runs them in the same ranges as game servers. Regions include Doha (Qatar), Dammam (Saudi Arabia), Bahrain, Amsterdam, Paris, Finland, Los Angeles, Chicago, US West, São Paulo, Tokyo, Singapore, Seoul, Taipei and Sydney. Some cloud regions don't answer pings, so they show **n/a**.

To check it's working, start a match and press **Ctrl+Shift+N**: the network overlay shows the server code (for example `AMS1` for Amsterdam or `GMEC1` for Doha).

- It doesn't touch game files, memory, Steam or Battle.net. It only adds firewall rules.
- All rules sit in one firewall group, **Universal Server Selector**, named per game (for example `Universal Server Selector - cs2 - fra`). The app only ever adds or removes its own rules, and only for the game you're applying. Rules made by the older Deadlock Server Selector (group **Deadlock Server Selector**) are recognised as Deadlock's and replaced the next time you click **Apply**.
- If Steam (or Google Cloud / AWS for Overwatch) can't be reached, it uses the last list it saved in `%LOCALAPPDATA%\UniversalServerSelector`.

## Using it

1. Run `UniversalServerSelector.exe` and accept the administrator prompt (firewall rules need it).
2. Pick your game with the tabs at the top of the Servers page.
3. Open **More** and pick a preset (for example **Europe**), or switch regions off yourself.
4. Click **Apply**.
5. Restart the game so it measures pings again, then queue.

Blocked regions show a red **BLOCKED** tag. With **Only affect this game** on, the app's own pings still get through, so you keep seeing the ping. In **All programs** mode the ping changes to "no reply".

To go back to normal, pick the game and click **Unblock all**.

### Good to know

- The blocks keep working with the app closed and after a restart: they're Windows Firewall rules. Open the app and click **Unblock all** to remove them.
- Deadlock and CS2 share many Steam relays. Keep **Only affect this game** on (the default) so blocking a region for one game doesn't block it for the other.
- If a game's exe can't be found, the app won't apply blocks for it in **Only affect this game** mode (they would hit every program). Use **Settings > Browse** to pick the exe, for example `cs2.exe` in `Counter-Strike Global Offensive\game\bin\win64`.
- Blocking your closest region raises your ping, and queues can take longer with fewer regions.
- Valve sometimes changes relay IPs. If a region says **IPS CHANGED**, click **Apply** to refresh the rules.
- You can't switch off every region; the app stops you, because the game would find no server.

## Building

Needs Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build -c Release
```

Single exe (needs the .NET 8 Desktop Runtime on the PC that runs it):

```powershell
dotnet publish src/UniversalServerSelector -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Self-contained exe (bigger, runs without installing .NET):

```powershell
dotnet publish src/UniversalServerSelector -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
```

## Making a release

Releases are built by GitHub Actions (`.github/workflows/release.yml`) when a version tag is pushed:

1. Bump `<Version>` in `src/UniversalServerSelector/UniversalServerSelector.csproj`.
2. Optionally write `release-notes/vX.Y.Z.md` (otherwise GitHub generates notes).
3. Commit, then tag and push:

```powershell
git tag v0.5.0
git push origin main v0.5.0
```

The workflow runs `scripts/package.ps1`, which builds both zips (each with `LICENSE.txt` and a quick-start `README.txt`), runs each exe's hidden `--selftest` (loads the window, theme and logo and reads every game's firewall rules without showing anything), and only then publishes the release. **Actions > Release > Run workflow** builds and tests without publishing. You can also run the script locally; the zips land in `dist/`.

The all-in-one build leaves out .NET's translated resource packs and the unused WinForms libraries (see `UniversalServerSelector.csproj`), which keeps the zip around 50 MB instead of 63 MB.

## Adding a game

Steam games that use the relay network are one entry in `src/UniversalServerSelector/Core/GameInfo.cs`: an id, name, exe, Steam folder and Steam app id. The game switcher, Settings card, presets and firewall rules all come from that list.

Game icons are read from the game's exe on the user's PC. For a game that isn't installed, the app downloads the official desktop icon Steam publishes for it, using the `clienticon` hash from the game's Steam app info (`SteamClientIcon` in `GameInfo.cs`), and caches it. No game artwork is stored in this repository.

## Logo and icon

The logo is original vector art in `src/UniversalServerSelector/Logo.xaml`. After changing it, regenerate the app icon and README images:

```powershell
dotnet run --project tools/IconExport -- .
```

## Project layout

- `src/UniversalServerSelector/Core/GameInfo.cs` lists the supported games.
- `src/UniversalServerSelector/Core/SdrConfigClient.cs` downloads and caches each game's Steam relay list.
- `src/UniversalServerSelector/Core/OverwatchRegions.cs` builds Overwatch's regions from the Google Cloud / AWS lists and Blizzard's ranges.
- `src/UniversalServerSelector/Core/RegionCatalog.cs` groups regions by continent.
- `src/UniversalServerSelector/Core/Pinger.cs` pings each region.
- `src/UniversalServerSelector/Core/FirewallManager.cs` adds and removes the per-game firewall rules.
- `src/UniversalServerSelector/Core/GameLocator.cs` finds each game's exe and checks whether it's running.
- `src/UniversalServerSelector/Core/UpdateChecker.cs` checks GitHub for new releases and installs them.
- `src/UniversalServerSelector/GameState.cs` holds one game's regions, rules and settings while the app runs.
- `src/UniversalServerSelector/AppSettings.cs` saves settings to `%LOCALAPPDATA%\UniversalServerSelector\settings.json`.
- `src/UniversalServerSelector/MainWindow.xaml` is the window (WPF), with the intro, sidebar, game switcher, pages and presets; `Theme.xaml` holds the dark theme.
- `src/UniversalServerSelector/PopItem.cs` is one region card's state.

## Credits

- **Created by** [SwiftCS](https://github.com/SwiftCS)
- **Built with AI:** made with the help of [Claude](https://claude.com/claude-code) by Anthropic
- **Server data:** Valve's Steam Datagram Relay network; Google Cloud and AWS published IP ranges; public routing data (RIPEstat) for Blizzard's ranges

## License

[MIT](LICENSE). Free to use, change and share.
