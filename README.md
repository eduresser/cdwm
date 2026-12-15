# CosmicDWM

CosmicDWM (`cdwm.exe`) brings the keyboard-driven automatic tiling of the [COSMIC](https://github.com/pop-os/cosmic-comp)
desktop to Windows. Windows are arranged automatically on each screen; you focus, move, swap, resize, stack and float
them from the keyboard. Differences from COSMIC: size rules that respect each app's minimum size, geometric focus,
smarter moves and a tab bar for stacks.

It lives in the system tray and uses Windows virtual desktops as dynamic workspaces. It does not change Windows'
look or settings. The only things it draws are the stack tab bar and the drop preview while you drag a window; on
Windows 11 it also colours the focused window's border.

## Install

Requires Windows 10 22H2 or Windows 11 24H2+, x64. On Windows 11 21H2–23H2 windows still tile, but dynamic workspaces
are unavailable (the tray tooltip says so).

1. Download `CosmicDWM-Setup-x.y.z.exe` (and its SHA-256) from the GitHub releases page.
2. Run it and accept the UAC prompt. The installer is not code-signed, so SmartScreen may warn first.
3. CosmicDWM starts when the installation ends; its icon appears in the tray.

The installer puts `cdwm.exe` in `Program Files\CosmicDWM`, adds a Start menu shortcut and registers a scheduled task
named `CosmicDWM` that starts it **elevated at every logon, without UAC prompts**. Elevation is what lets it manage
administrator windows (Task Manager, admin terminals, installers).

- Silent install: `CosmicDWM-Setup-x.y.z.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`
- Upgrade: run a newer installer. It quits the running instance, replaces the files and the logon task, and restarts.
- Uninstall: remove "CosmicDWM" in Settings › Apps. Settings (`%APPDATA%\CosmicDWM`) and logs
  (`%LOCALAPPDATA%\CosmicDWM\logs`) stay; delete them by hand if you want them gone.

## Keyboard shortcuts

Super is either Windows key. Directions use the arrows only.

| Shortcut | Action |
|---|---|
| Super+←→↑↓ | Focus the window in that direction (never crosses the screen edge) |
| Super+U / Super+I | Focus out (select the parent group) / focus in |
| Super+Shift+←→↑↓ | Move the window; past the screen edge it goes to the neighbouring workspace |
| Super+X (hold) | Swap mode: arrows pick the target, releasing Super commits, Esc cancels. X may be released first (some keyboards drop the arrow of a three-key chord); pressing X again also commits |
| Super+R (hold) | Resize mode: → widens, ← narrows, ↓ heightens, ↑ shortens; holding an arrow repeats and speeds up. Ends on releasing Super, Esc or pressing R again; R may be released first |
| Super+O | Toggle the orientation of the focused window's group |
| Super+S / Super+Shift+S | Toggle stacking (windows share one area with a tab bar) / dissolve the stack |
| Super+. / Super+, | Next / previous tab in the focused stack |
| Super+Y | Toggle tiling on the current workspace |
| Super+Shift+G | Toggle floating for the focused window |
| Super+M | Toggle maximize |
| Super+Q | Close the focused window |
| Super+Ctrl+← or ↑ / → or ↓ | Previous / next workspace; past either end it creates a temporary empty one |
| Super+Ctrl+Shift+← or ↑ / → or ↓ | Move the window to the previous / next workspace and follow it |
| Super+1..9 / Super+0 | Go to workspace 1–9 / the empty workspace at the end (created if the last one is in use) |
| Super+Shift+1..9 / Super+Shift+0 | Move the window to workspace 1–9 / to the empty one at the end, and follow it |
| Super+Alt+←→↑↓ | Focus the monitor in that direction |
| Super+Shift+Alt+←→↑↓ | Move the window to the monitor in that direction and follow it |
| Super+Tab / Super+W | Open Task View (workspaces) |
| Super+T / Super+B / Super+F | Open Windows Terminal / the default browser / your home folder in Explorer |

Other Windows shortcuts keep working: Win alone still opens Start, and Win+L, Win+A, Win+Space and
Ctrl+Alt+Del are never intercepted. Apps started with Super+T/B/F run as your normal (non-administrator) user.

On a precision touchpad, a three-finger horizontal swipe past the last (or first) workspace creates a temporary empty
one, like Super+Ctrl+arrow does. That workspace is made when the fingers land; if the swipe turns out vertical (Task
View), the unused empty workspaces are removed right away. Three fingers touching the touchpad while Task View is
shown close it, and that touch makes or switches no workspace.

Each workspace is a Windows virtual desktop and each monitor has its own layout per workspace. An empty workspace you
leave is removed, unless you renamed it in Task View. Super+Tab and Super+W remove the empty ones before showing it.

### Mouse

- Dragging a tiled window shows a drop preview; dropping re-arranges the layout and takes precedence over Windows Snap.
- Dragging the edge of a tiled window resizes its neighbours with it.
- On a stack's tab bar: click a tab to switch, use its close button to close that window, drag a tab off the bar to
  take the window out of the stack, or drag the stack handle to move the whole stack.

## Usage

- **Tray icon**: COSMIC's tiling glyph, showing whether tiling is on for the workspace on screen. Left click opens the
  settings panel; right click opens a menu with *Open* and *Quit*. The tooltip lists anything not working fully.
- **Start menu shortcut**: opens the panel of the running instance, or starts one. Without administrator rights it
  asks Windows to run the `CosmicDWM` logon task so it comes back elevated; if that is refused it runs unelevated.
- One instance per session. `cdwm.exe --quit` closes the running one (the installer uses it).
- **Quit** (tray menu, `--quit`, sign-out) saves settings and leaves every window where it is.
- **Logs**: `%LOCALAPPDATA%\CosmicDWM\logs\cdwm-yyyyMMdd.log`, up to 10 MB a day, deleted after 7 days. Windows are
  identified by process and class name only; titles are never logged.

### Settings panel

Changes apply immediately and are saved 0.5 s after the last one, and on quit.

| Setting | Range / default |
|---|---|
| Tile current workspace | on/off for the workspace on screen |
| New workspace behavior | Tiled (default) or Floating |
| Active hint | on (default); colours the focused window's 1 px border. Windows 11 only |
| Active hint colour | Windows accent colour by default, or a custom `#RRGGBB` (Windows 11 only) |
| Gap between windows | 0–500 px, default 8 |
| Extra gap at screen edges | 0–500 px, default 0 |

### Settings file

Settings live in `%APPDATA%\CosmicDWM\settings.json`. These options exist only in the file and are read at the next
start:

- `tabBar` (default `true`), `tabBarHeight` (default `28`): the tab bar on stacked windows.
- `dropPreview` (default `true`): the highlighted drop area while dragging.
- `taskbarAllWorkspaces` (default `true`): the taskbar shows the apps of every workspace while CosmicDWM runs; your
  own Windows choice returns on quit or uninstall. `false` leaves the taskbar as you set it.
- `launch.terminal`, `launch.browser`, `launch.files`: replace the command run by Super+T/B/F (`null` keeps the default).
- `disableOpenAnimation` (default `false`, experimental, never written by CosmicDWM): turns off Windows' open animation
  on each new window, so it does not play where the app opened it before CosmicDWM moves it. The log records, per
  window, whether Windows accepted it and whether the window was already visible.

A damaged file is set aside as `settings.json.bad` and defaults are used. Out-of-range values are clamped; unknown
keys are kept on save.

## Known limitations

- **No h/j/k/l navigation.** Win+L always locks the computer and cannot be intercepted.
- **Floating is Super+Shift+G, not Super+G.** Win+G belongs to the Xbox Game Bar. This is the only shortcut that
  differs from COSMIC.
- **Windows 10**: a workspace cannot be created before the first one, so moving past it does not wrap or add one.
- **Not elevated** (for example, the logon task was removed): administrator windows are left alone and the shortcuts
  stop working while one has focus. The tray tooltip says "Not elevated: administrator windows are not managed".
- **Windows 11 Administrator protection** is not supported: elevated programs run under a hidden separate account, so
  settings would be stored in its profile and starting elevated at logon is not guaranteed.
- No code signing and no automatic update yet.

## Development

Requires Windows 10/11 and the .NET 10 SDK (10.0.100 or a later feature band, see `global.json`).

```powershell
dotnet restore
dotnet build Cdwm.slnx -c Release --no-restore
dotnet test --project tests/Cdwm.Core.Tests/Cdwm.Core.Tests.csproj -c Release
```

`Cdwm.Core` is platform-free and holds the tiling logic and its tests; `Cdwm.App` is the WPF tray app.

Pushing a `v*` tag runs the release workflow on Windows. It builds the self-contained `cdwm.exe` and the installer,
installs it silently, checks the logon task, uninstalls it, then attaches the installer and its SHA-256 to a GitHub
release.

`assets/icons/cdwm.ico` is generated from the COSMIC tiling SVG by `tools/make-ico.sh` (ImageMagick) and is committed.
Re-run it only when the source SVG changes.

## Credits

- **Icons** by System76, unchanged (each file in `assets/icons/` names its source repository, path and commit):
  - `com.system76.CosmicAppletTiling.On.svg`, `.Off.svg` (tray icon) — [pop-os/cosmic-applets](https://github.com/pop-os/cosmic-applets), Pop Symbolic Icon Theme, CC BY-SA 4.0.
  - `com.system76.CosmicAppletTiling-symbolic.svg` (app, installer and Start menu icon; source of `cdwm.ico`) — [pop-os/cosmic-applets](https://github.com/pop-os/cosmic-applets), GPL-3.0-only.
  - `window-stack-symbolic.svg` (stack tab bar) — [pop-os/cosmic-icons](https://github.com/pop-os/cosmic-icons), CC BY-SA 4.0.
- **Tiling behaviour** ported from System76's [cosmic-comp](https://github.com/pop-os/cosmic-comp) (GPL-3.0).
- **Virtual desktop interop definitions** vendored from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop) (MIT).

Attributions are in `THIRD-PARTY-NOTICES.md`; licence texts are in `LICENSES/`.

## Licence

GPL-3.0 — see [LICENSE](LICENSE). The icons keep their own licences, listed above.
