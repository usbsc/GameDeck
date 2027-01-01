# GameDeck
A fast, native game launcher for Windows 11. GameDeck finds installed games from several stores, puts them in one library, and starts them with per-game settings.

The UI is a WPF window with a matte, green-accent style and the GameDeck gamepad logo. It has a custom title bar, a collapsible sidebar, dark, light, and system themes, and a layout that fills the window and reflows when you resize it. Settings use clear drop-down menus and short notes. It is one `GameDeck.exe`. The file uses the green GameDeck gamepad icon, so Explorer and shortcuts show it. The build uses only the .NET Framework 4 compiler and files that come with Windows.

## Run

Double-click `GameDeck.exe`.

GameDeck scans on start, then shows the library at once on later starts from the local cache. Press **Rescan** to scan again.

- **Rail**: **Library**, **Installed**, **Upscaling Profiles**, **Settings**. The button at the top left collapses and opens the rail.
- **Search**: press `Ctrl+K` (or `Ctrl+F`), then type a game name or source.
- **Filter pills**: All, Steam, Epic, GOG, Local / Standalone, Favorites.
- **Game cards**: show a cover image, the game name, play time, and a **Play** button. Click a card to open its detail view. Drop a PNG, JPG, BMP, GIF, or TIFF image on a card to make it the cover. Right-click a card to change or remove its cover, back up or restore saves, or hide the game.
- **Add game**: add an `.exe` or `.lnk` file by hand with **Browse**, or drop files on the window.
- **Rescan**: scan all sources again.
- **Theme**: switch between dark and light with the theme button in the title bar, or pick Dark, Light, or System in **Settings**.
- **Window position**: GameDeck reopens at the size and position it had when you closed it. It moves the window back on screen if a saved position is no longer visible.

## Game detail view

Click a card to open the detail view. It shows a banner, the play time, the last played date, and the game path.

- **Play**: start the game with the settings below.
- **Change cover**: pick an image file for this game only.
- **Favorite**: mark the game for the Favorites pill.
- **Hide**: remove the game from the library without deleting files or settings. Show it again from **Settings > Hidden games**.
- **Save backups**: pick the game's save folder with **Browse**, then **Back up saves** to copy it into the GameDeck data folder. **Restore saves** copies the newest backup back into that save folder. Files with the same name are overwritten; other files stay.
- **Launch mode**: pick the default from Settings, let the game choose, or force Windowed, Borderless, or Fullscreen for this game. GameDeck adds the matching start option.
- **Quick launch settings**: drop-down menus for extra launch options, start-in folder, launch method, process priority, CPU cores, upscaling, and the upscale method for this game. Most games work best with the default choices.
- **Extra launch options**: choose **None** or **Custom options...**. Custom shows a small text box for options from a game guide.
- **Start-in folder**: automatic (the game folder) or a folder you pick with **Browse**.
- **Run before launch** and **Run after the game closes**: choose **None** or a program or script with **Browse**. Environment variables are under **Show advanced options**.

Click **Close**, press `Esc`, or click the area outside the card to close the detail view.

## Upscaling Profiles page

This page has global defaults and a per-game override list.

- **Upscale games on launch**: on or off.
- **Method**: drop-down with FSR 1.0, NIS, Lanczos, Bicubic, Bilinear, Integer, or Nearest. A short note below explains the chosen method.
- **Sharpness**: slider from 0 to 100 percent.
- **Output size**: drop-down with Same as game, 2560 x 1440, 3840 x 2160, 5120 x 1440, or Custom. With Custom, the **Capture size** drop-down picks the size the upscaler reads: match the game window, or 1280 x 720 up to 3840 x 2160.
- **Frame limit**: drop-down with Off, 30, 60, 90, 120, 144, 165, or 240 FPS.
- **Lock and clamp the cursor to the game window**.
- **Performance overlay**: on or off.
- **Live toggle**: `Alt+F11`.

Each game row has three drop-downs for upscaling (**global**, **on**, or **off**), the method, and sharpness. They apply to that game only.

### What the upscaler does now

GameDeck starts a second hidden copy of `GameDeck.exe` with `--upscale <request.json>` when a game starts and the upscaler is on. This hidden process:

1. Finds the game window.
2. Copies the game window image with GDI (`BitBlt`). It reads `RenderWidth` and `RenderHeight` when they are set.
3. Copies the image into a second buffer of the output size. Then it draws that buffer over the game window with `StretchBlt`.
4. Uses smooth scaling for every mode except Nearest and Integer. Those two use sharp (nearest neighbour) scaling.
5. Delays each frame to keep the frame limit when it is above 0. It uses a short 4 ms wait when the limit is 0.
6. Clamps the cursor to the game window when **Lock and clamp** is on.
7. Switches between on and off when you press the live toggle key.

The hidden process writes its state to `upscale.json` about two times each second. It deletes that file and the request file when it stops.

The upscaler does **not** run GPU shaders. FSR 1.0, NIS, Lanczos, Bicubic, and Bilinear do not compute their own filters. All of them use the same smooth stretch. Sharpness is saved but has no effect on the image. The performance overlay switch is saved but no overlay is drawn. The algorithm descriptions on the page describe filters that are not active yet.

The upscaler is experimental. It reads pixels from the game window and draws them over it. It was not tested with a running game.

## Settings page

- **Appearance**: **Theme** drop-down (Dark, Light, or Follow Windows). The window fills the screen area you give it, reflows when resized, and uses your Windows display scale. Maximizing fits the monitor work area and does not cover the taskbar.
- **Sort games by**: drop-down with Name, Size, Store, Play time, or Last played.
- **Card layout**: drop-down with Grid of cards or Compact list.
- **Default launch mode**: drop-down with Game chooses, Windowed, Borderless, or Fullscreen. Each game can override it in its details.
- **Hidden games**: shows each hidden game with a **Show** button.
- **Data**: **Rescan now** and **Back to Library**. The page notes that all data stays in your AppData folder.

Every change is saved at once to `settings.json`.

## What it finds

| Source | How GameDeck looks for it |
| --- | --- |
| Steam | `libraryfolders.vdf`, `appmanifest_*.acf`, and the Steam registry path |
| Epic | Epic uninstall links in the registry, plus `.item` manifests |
| GOG | GOG registry entries |
| EA | EA uninstall entries |
| Ubisoft | Ubisoft uninstall entries |
| Battle.net | Battle.net uninstall entries |
| Roblox | Newest `RobloxPlayerBeta.exe` in the local Roblox folder |
| Xbox | Games under `C:\XboxGames` |
| Standalone | Selected Windows uninstall entries with a game title, publisher, or folder |

Duplicates are merged. A store copy wins over a copy found by another source. Launchers, runtimes, anti-cheat tools, editors, and other non-game items are skipped. Two examples are Twinmotion and the Gaijin downloader.

GameDeck reads manifests, the registry, and known folders only. It does not crawl the whole disk and uses no network connection. The only background process is the hidden upscaler, and it runs only while a game with the upscaler on is active.

## Categories

Custom games get a category in the Add game dialog. The drop-down list is: Local, Indie, Steam, Epic, GOG, Other. The dialog starts at Local. Scan results keep their store name as the source label.

## Data files

All data stays in `%LOCALAPPDATA%\GameDeck`:

| File | Contents |
| --- | --- |
| `catalog.json` | Last scan result. |
| `custom-games.json` | Games you added by hand. |
| `settings.json` | Theme, rail state, sort, layout, default launch mode, upscaler settings, and per-game profile: favorite, play time, last played date, launch mode, launch options, start-in folder, priority, CPU cores, hooks, environment variables, and upscale override. |
| `upscale.json` | State of the running hidden upscaler: game, active flag, mode, sizes, and measured frames per second. It exists only while the upscaler runs. |
| `backups\<game>\<date>\` | Save folder backups. Each backup is a timestamped copy of the game's save folder. |
| `covers\` | Custom cover images that you set for a game. |
| `log.txt` | Short event log: scan, theme change, game launch, hide, cover change, backup, restore, and errors. |

GameDeck creates each file when it needs it. A missing file is fine. No account, telemetry, or admin rights are needed.

## Covers

Six games have cover art built into `GameDeck.exe` from `assets/covers`:

- Counter-Strike 2, Battlefield 1, War Thunder, World of Warships (Steam app ids 730, 1238840, 236390, 552990)
- Hell Let Loose (key `steam-686810`, also used for the Epic copy)
- Roblox (key `roblox`)

The build script embeds every `assets/covers/*.jpg` file. To add art for another Steam game, drop `steam-<appid>.jpg` in that folder, then rebuild. Cards with no art use a generated gradient cover.

You can also set a cover from the app. Drop an image on a game card, or use **Change cover** in the game details or **Change cover image...** in the card menu. GameDeck copies the image into `%LOCALAPPDATA%\GameDeck\covers` and keeps the original file.

## Source files

| File | Role |
| --- | --- |
| `src/GameDeck.Backend.cs` | Data models, JSON store, settings, launch config, and the event log. |
| `src/GameDeck.Scanner.cs` | Game discovery from stores and the registry, the classifier, duplicate merge, and the launcher that starts games and runs hooks. |
| `src/GameDeck.Upscaler.cs` | Upscale settings and text, the hidden `--upscale` host, and the helper that starts it. |
| `src/GameDeck.UI.cs` | WPF window logic: rail, filter pills, cover grid, detail view, Add dialog, upscaler page, settings page, palettes, and art loader. |
| `src/GameDeck.Bind.cs` | Parses the embedded XAML, binds named controls to fields, and holds the theme brush table. |
| `src/GameDeck.xaml` | Window layout, styles, and dialogs. Embedded as an assembly resource and parsed at run time. |
| `src/GameDeck.exe.manifest` | DPI awareness and supported Windows versions. |
| `build.ps1`, `build.cmd` | Build scripts. |

`src/old/` and `src/GameDeck.cs` are the old source and are not part of the build.

## Build

You need Windows with .NET Framework 4.x. That is already part of Windows 10 and 11. GameDeck uses the C# compiler and WPF files that ship with Windows, so there are no packages to install.

Double-click `build.cmd`, or run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

This builds `GameDeck.exe` in the project folder.

## Command line

```text
GameDeck.exe --scan
GameDeck.exe --upscale <request.json>
```

`--scan` prints the detected library to standard output in the form `<source> | <name> | <path> | <size>`, then a final line `<count> games`. It skips the UI. `--upscale <request.json>` runs the hidden upscaler process. GameDeck uses it itself when it starts a game.

## Known limits

- The upscaler does not run GPU shaders. It uses GDI capture and a stretch fallback only. See "What the upscaler does now".
- Games must be installed. Cloud-only library entries with no manifest and no folder on disk are not shown.
- Xbox games are launched by their executable. Some protected Store games may need the Xbox app instead.
- The cache is local. Copy the data folder to another PC, or run a scan there.
- Save backups copy the folder you choose. GameDeck does not find save folders for you. Restore copies the newest backup over files with the same name and does not delete other files in the save folder.
- Checks were done on this PC only, headless: build, `--scan` with 7 games, and offscreen UI checks of the responsive layout (940x640 to 1200x760), all drop-down menus, per-game launch settings, theme switching, cover loading with its fallback, hidden games, save backups, custom covers, last played sort, window bounds, and maximize work-area bounds. Game starts, hooks, file pickers, and the upscaler were not tested with a running game. Earlier renders are in `screenshots/`.
