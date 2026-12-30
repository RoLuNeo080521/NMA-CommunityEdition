<div align="center">
  <h1>NMA Community Edition</h1>
  <p><strong>A community fork of the Nexus Mods App, built for modding on Linux, and available for Windows too.</strong></p>
  <p>
    <a href="https://github.com/RoLuNeo080521/NMA-CommunityEdition/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/RoLuNeo080521/NMA-CommunityEdition?sort=semver"></a>
    <a href="https://github.com/RoLuNeo080521/NMA-CommunityEdition/actions/workflows/tests.yml"><img alt="Tests" src="https://github.com/RoLuNeo080521/NMA-CommunityEdition/actions/workflows/tests.yml/badge.svg"></a>
    <a href="./LICENSE.md"><img alt="License: GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-blue"></a>
  </p>
</div>

---

## Why this fork

Nexus Mods [paused the Nexus Mods App](https://help.nexusmods.com/article/164-discontinuing-the-nexus-mods-app-faq) to focus on Vortex. Vortex is a Windows app, so Linux players lost their native mod manager.

**NMA Community Edition** keeps the app going for them. It handles Steam and Proton, GOG and Epic games installed with Heroic, GOG games installed with Lutris, and Wine prefixes, and it ships as a single AppImage. A Windows installer and zip are built from the same code.

> This is an **unofficial fork**. It is not affiliated with, endorsed by or supported by Nexus Mods. All credit for the original application goes to the upstream team and contributors.

## What the fork adds

- **GOG games installed with Lutris** are detected and launched, with recent Lutris versions and the Flatpak build.
- **Epic games installed with Heroic** are detected and launched through Heroic, native and Flatpak.
- **Game versions newer than the Nexus file database** (for example Cyberpunk 2077 2.5) are handled safely. NMA takes the game folder as it first indexed it as the original game files, so "Clean folder" no longer deletes the game.
- **Fallout 4 end to end**, F4SE included, on Steam through Proton.
- **Files in the Wine prefix**: for a game run with Proton, Heroic or Lutris, NMA puts what the game reads from AppData and Documents in the game's Wine prefix, where the game looks for it: the plugins.txt of Skyrim and Fallout 4, the mods of Baldur's Gate 3.
- **REDmod with every Linux launcher**: NMA deploys the REDmods of Cyberpunk 2077 installed with Steam, Heroic or Lutris, in the game's Wine prefix, and tells you when REDmod fails.
- **Cyberpunk 2077 mods where they belong**: Cyber Engine Tweaks mods go to the Cyber Engine Tweaks mods folder, even when they ship an `info.json` or are packed without their game path.
- **Missing requirements**: for Cyberpunk 2077, Skyrim Special Edition, Fallout 4 and The Witcher 3, the health check warns when a mod needs another mod that its Nexus Mods page lists as a requirement, and that isn't installed or is disabled. A requirement that the mod author describes as recommended or optional is only a suggestion. While you're logged in, it also checks the files that each file requires, and warns when you have a version that the mod doesn't accept. Stardew Valley, Baldur's Gate 3 and Bannerlord keep their own dependency checks.
- **File conflicts**: for every game, the health check lists the enabled mods that change the same files, and which one wins. For Cyberpunk 2077, it also looks inside the `.archive` files, and lists the mods that change the same meshes, textures or other resources of the game. For The Witcher 3, it does the same with the `.bundle` files, and warns when mods change the same scripts, which have to be merged. For Skyrim Special Edition and Fallout 4, it lists the mods whose plugins change the same records of the game, except the ones that a patch already takes care of.
- **Recommended order**: in the File Conflicts page, a button suggests which mods should win over others, and why: the rules of your collections, the requirements and optional files on Nexus Mods, and the lists of [LOOT](https://loot.github.io) for Skyrim Special Edition and Fallout 4. You choose the changes you want, and can undo them. For Cyberpunk 2077, it also changes the order of the `.archive` files, by renaming them.
- **The Play button follows the running game** on Linux, through launcher-to-game hand-offs.
- **No telemetry.** No diagnostic or usage data is sent to Nexus Mods. The app identifies itself as NMA Community Edition to the Nexus Mods API.
- **A missing game no longer breaks the app.** If a managed game is uninstalled or moved, its loadouts are hidden until the game is found again.
- **Many fixes to mod files and downloads**: files shared by two mods, deleted files that came back, downloads stuck "in progress", leftover temporary archives.
- **Kept up to date**: ships .NET 10 and the latest runtime patch, keeps its dependencies free of known vulnerabilities, and tells you when a new release is out.

The [release notes](../../releases) list every change.

## Supported games

| Game | Notes |
|---|---|
| Cyberpunk 2077 | REDmod load order and deployment |
| Stardew Valley | SMAPI mods |
| Skyrim Special Edition | SKSE launch |
| Fallout 4 | F4SE launch |
| Baldur's Gate 3 | |
| Mount & Blade II: Bannerlord | |
| The Witcher 3: Wild Hunt | Mods, DLC and menu mod files; no Script Merger or load order yet |

On Linux, NMA finds games installed with:

- **Steam**, native and Proton games
- **Heroic Games Launcher** (GOG and Epic Games Store)
- **Lutris** (GOG), native and Flatpak
- **Wine prefixes** (GOG and Epic Games Store installs)

On Windows, NMA finds games installed with **Steam**, **GOG** and the **Epic Games Launcher**.

## Install

### Linux

Download `NMAcommunity.App.x86_64.AppImage` from the [latest release](../../releases/latest), make it executable and run it:

```bash
chmod +x NMAcommunity.App.x86_64.AppImage
./NMAcommunity.App.x86_64.AppImage
```

- On a system without FUSE, run it with `APPIMAGE_EXTRACT_AND_RUN=1 ./NMAcommunity.App.x86_64.AppImage`.
- Data lives in `~/.local/share/NMAcommunity.App/`, and logs in `~/.local/state/NMAcommunity.App/`. Both are separate from the official app, so the two can be installed side by side.

### Windows

Download one of these files from the [latest release](../../releases/latest):

- `NMAcommunity.App.x64.exe`, the installer. It installs NMA for your user, without administrator rights.
- `NMAcommunity.App-<version>.win-x64.zip`, to run NMA from any folder. Before extracting it, open its properties and tick **Unblock**, then run `NMAcommunity.App.exe` from the extracted folder.

Neither file is signed, so Windows SmartScreen warns the first time you run them: click **More info**, then **Run anyway**.

- Data and logs live in `%LOCALAPPDATA%\NMAcommunity.App\`, separate from the official app.
- NMA leaves the Nexus Mods download links ("Mod Manager Download") to the mod manager that has them, such as Vortex, unless you turn on **Handle Nexus Mods download links** in the settings and restart. Vortex and Mod Organizer 2 take these links over when they start.
- Don't copy the folder of the official app into NMA's: its settings would send NMA back to the official app's folders. To move from the official app, start from clean game files (remove your mods in the official app, or verify the game files in your launcher), then download your mods again from your download history on Nexus Mods.

## Roadmap

The fork follows what players need rather than a fixed plan. Likely next steps:

- **More games**, such as Starfield, Fallout: New Vegas and Oblivion, as time and testing allow.
- **More Linux launchers**: Lutris beyond GOG, Bottles.
- **Bug fixes first.** Reports on the [issues page](../../issues) set the priorities.

Suggestions and pull requests are welcome.

## Building from source

```bash
git clone --recurse-submodules https://github.com/RoLuNeo080521/NMA-CommunityEdition.git
cd NMA-CommunityEdition
dotnet build --configuration Release
```

You need:

- the .NET 10 SDK;
- network access to `data.nexusmods.com` during the build;
- the git submodules. In an existing clone, fetch them with `git submodule update --init --recursive`.

[`CLAUDE.md`](./CLAUDE.md) documents the build, tests, AppImage packaging and releases. It is written in French.

## Made with Claude

NMA Community Edition is maintained by [RoLuNeo080521](https://github.com/RoLuNeo080521) with **[Claude Code](https://claude.com/claude-code)**, Anthropic's AI coding assistant. Since v1.1.0, the fork's fixes and features have been built together:

- **Claude** tracks bugs down to their root cause, writes the fixes and their tests, and prepares the pull requests and release notes.
- **The maintainer** decides what goes in, tests each release and publishes it.

That partnership is what lets a one-person fork ship fixes this quickly. Commits written with Claude carry a `Co-Authored-By: Claude` trailer, and [`CLAUDE.md`](./CLAUDE.md) holds the project rules Claude works by.

## Credits

All credit for the original application goes to the **Nexus Mods team** and the upstream contributors. The original repository is [Nexus-Mods/NexusMods.App](https://github.com/Nexus-Mods/NexusMods.App), and this fork builds on their work.

## License

GPL-3.0-only, as inherited from the upstream project. All original copyright notices are kept. The full text is in [`LICENSE.md`](./LICENSE.md).
