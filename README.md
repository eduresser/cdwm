# CosmicDWM

CosmicDWM (`cdwm.exe`) brings the keyboard-driven automatic tiling of the [COSMIC](https://github.com/pop-os/cosmic-comp)
desktop to Windows. Windows are arranged automatically on each screen, and you focus, move, swap, resize, stack and
float them from the keyboard. It follows COSMIC's tiling with a few refinements: size rules that respect each app's
minimum size, geometric focus, smarter moves and a tab bar for stacks.

It runs from the system tray only. It uses the real Windows virtual desktops as dynamic workspaces and never changes
Windows' look or settings: the only things it draws are a tab bar on stacked windows and a drop preview while you drag
a window, all styled after Windows 11. On Windows 11 it also colours the focused window's own border.

## Requirements

- Windows 10 22H2 or Windows 11 24H2 and later, x64.
- Older Windows 11 builds (21H2 to 23H2) still tile, but dynamic workspaces are unavailable; the tray tooltip says so.

## Install

1. Download `CosmicDWM-Setup-x.y.z.exe` (and its SHA-256) from the GitHub releases page.
2. Run it and accept the single administrator (UAC) prompt. The installer is not code-signed yet, so Windows
   SmartScreen may warn you first.
3. CosmicDWM starts on its own when the installation ends; its icon appears in the tray.

The installer puts `cdwm.exe` under `Program Files\CosmicDWM`, adds a Start menu shortcut and registers a scheduled
task named `CosmicDWM` that starts it **elevated at every logon, without UAC prompts**. Running elevated is what lets
CosmicDWM manage administrator windows (Task Manager, admin terminals, installers).

Silent install: `CosmicDWM-Setup-x.y.z.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`.

Upgrading: run a newer installer. The running CosmicDWM quits, the files and the logon task are replaced, and it
starts again.

## Uninstall

Remove "CosmicDWM" from Settings › Apps. The running CosmicDWM quits, the logon task and the program folder are
removed. Your settings (`%APPDATA%\CosmicDWM`) and logs (`%LOCALAPPDATA%\CosmicDWM\logs`) are left in place; delete
those folders if you want them gone too.

## Using it

- **Tray icon**: COSMIC's tiling glyph, showing whether tiling is on for the workspace on screen. Left click opens the
  settings panel; right click opens a menu with *Open* and *Quit*. The tooltip lists anything that is not working
  fully (for example "Not elevated: administrator windows are not managed").
- **Start menu shortcut**: opens the panel of the CosmicDWM already running. If none is running, it starts one; when
  started without administrator rights it asks Windows to run the `CosmicDWM` logon task instead, so it comes back
  elevated (if that is refused, it keeps running without elevation).
- Only one CosmicDWM runs per session. `cdwm.exe --quit` closes the running one (the installer uses it before an
  upgrade or uninstall).
- **Quit** (tray menu, `--quit` or signing out) saves the settings and leaves every window exactly where it is.

### Mouse

- Dragging a tiled window shows where it will land (the drop preview); dropping it there re-arranges the layout,
  taking precedence over Windows Snap.
- Dragging the edge of a tiled window resizes its neighbours along with it.
- On a stack's tab bar, click a tab to switch to it, use its close button to close that window, drag a tab off the
  bar to take that window out of the stack, or drag the stack handle to move the whole stack.

### Settings panel

Changes apply immediately and are saved half a second after the last change (and again on quit).

| Setting | Range / default |
|---|---|
| Tile current workspace | on/off for the workspace on screen |
| New workspace behavior | Tiled (default) or Floating |
| Active hint | on (default); colours the focused window's own 1 px border. Windows 11 only: Windows 10 cannot colour it |
| Active hint colour | follows the Windows accent colour by default, or a custom `#RRGGBB` (Windows 11 only) |
| Gap between windows | 0–500 px, default 8 |
| Extra gap at screen edges | 0–500 px, default 0 |

### Settings file

Everything lives in `%APPDATA%\CosmicDWM\settings.json`. A few options exist only in the file and are read at the
next start:

- `tabBar` (default `true`) and `tabBarHeight` (default `28`): the tab bar on stacked windows.
- `dropPreview` (default `true`): the highlighted drop area while dragging a window.
- `taskbarAllWorkspaces` (default `true`): while CosmicDWM runs, the taskbar shows the apps of every workspace; your
  own Windows choice comes back when it quits or is uninstalled. `false` leaves the taskbar as you set it.
- `launch.terminal`, `launch.browser`, `launch.files`: replace the command started by Super+T, Super+B and Super+F
  (`null` keeps the default).
- `disableOpenAnimation` (default `false`, experimental, never written by CosmicDWM): turns off Windows' open
  animation on each new window, so it does not play where the app opened the window before CosmicDWM moves it. The
  log says, per window, whether Windows accepted it and whether the window was already visible.

A damaged file is set aside as `settings.json.bad` and CosmicDWM starts with defaults. Values out of range are
brought back into range, and keys CosmicDWM does not know are kept when it saves.

### Logs

One file per day in `%LOCALAPPDATA%\CosmicDWM\logs\cdwm-yyyyMMdd.log`, at most 10 MB a day; files older than 7 days
are deleted at start. Windows are identified by process and class name only: window titles are never logged.

## Keyboard shortcuts

Super is either Windows key. Only arrows are used for directions.

| Shortcut | Action |
|---|---|
| Super+←→↑↓ | Focus the window in that direction (never crosses the screen edge) |
| Super+U / Super+I | Focus out (select the parent group) / focus in |
| Super+Shift+←→↑↓ | Move the window in that direction; past the edge of the screen it moves to the neighbouring workspace |
| Super+X (hold) | Swap mode: arrows pick the target, releasing Super commits, Esc cancels. X may be let go first (some keyboards drop the arrow of a three-key chord); pressing X again also commits |
| Super+R (hold) | Resize mode: → widens, ← narrows, ↓ heightens, ↑ shortens; holding an arrow repeats and speeds up. Ends on releasing Super, Esc or pressing R again; R may be let go first |
| Super+O | Toggle the orientation of the focused window's group |
| Super+S | Toggle stacking (windows share one area with a tab bar) |
| Super+Shift+S | Dissolve the stack |
| Super+. / Super+, | Next / previous tab in the focused stack |
| Super+Y | Toggle tiling on the workspace on screen |
| Super+Shift+G | Toggle floating for the focused window |
| Super+M | Toggle maximize |
| Super+Q | Close the focused window |
| Super+Ctrl+← or ↑ / → or ↓ | Previous / next workspace; going past either end creates a temporary empty one |
| Super+Ctrl+Shift+← or ↑ / → or ↓ | Move the window to the previous / next workspace and follow it |
| Super+1..9 / Super+0 | Go to workspace 1–9 / the empty workspace at the end (created if the last one is in use) |
| Super+Shift+1..9 / Super+Shift+0 | Move the window to workspace 1–9 / to the empty workspace at the end, and follow it |
| Super+Alt+←→↑↓ | Focus the monitor in that direction |
| Super+Shift+Alt+←→↑↓ | Move the window to the monitor in that direction and follow it |
| Super+T / Super+B / Super+F | Open Windows Terminal / the default browser / your home folder in Explorer |

Every other Windows shortcut keeps working as usual: Win alone still opens Start, and Win+L, Win+Tab, Win+A, Win+W,
Win+Space and Ctrl+Alt+Del are never intercepted. Apps started with Super+T, Super+B and Super+F run as your normal
(non-administrator) user.

Each workspace is a Windows virtual desktop, and each monitor of a workspace has its own layout. Workspaces are
dynamic: an empty workspace you leave is removed, unless you renamed it in Task View.

## Known limitations

- **No h/j/k/l navigation.** Win+L always locks the computer and cannot be intercepted, so directions use the arrows.
- **Floating is Super+Shift+G, not Super+G.** Win+G belongs to the Xbox Game Bar and cannot be taken over. This is
  the only shortcut that differs from COSMIC.
- **Workspaces on Windows 10** cannot be created before the first one, so moving past the first workspace does not
  wrap around or add one there.
- **Not elevated.** If CosmicDWM runs without administrator rights (for example when the logon task was removed),
  administrator windows are left completely alone, and its shortcuts do not work while an administrator window has
  focus. The tray tooltip shows "Not elevated: administrator windows are not managed".
- **Windows 11 Administrator protection** is not supported. With it on, elevated programs run under a hidden
  separate account, so settings would be stored in that account's profile and starting elevated at logon is not
  guaranteed.
- **Unsupported Windows builds** (Windows 11 before 24H2) run without dynamic workspaces.
- The installer is not code-signed and there is no automatic update in this version.

## Building and testing on Linux

The whole solution, including the Windows and WPF projects, compiles on Linux; only the platform-free core and its
tests run there. Windows-specific behaviour is checked on Windows 10 and Windows 11 machines.

Prerequisite: the .NET 10 SDK (10.0.100 or a later feature band).

```sh
dotnet restore
dotnet build Cdwm.slnx -c Release --no-restore
dotnet test --project tests/Cdwm.Core.Tests/Cdwm.Core.Tests.csproj -c Release
```

The same steps run in CI on every push and pull request. Release builds (the self-contained `cdwm.exe` and the
installer) are produced on Windows by the release workflow when a `v*` tag is pushed: it installs the new installer
silently, checks the logon task and uninstalls it before attaching the installer and its SHA-256 to a GitHub release.

The application icon `assets/icons/cdwm.ico` is generated from the COSMIC tiling SVG with `tools/make-ico.sh`
(ImageMagick). It is committed; re-run the script only when the source SVG changes.

## Credits

- **Icons** by System76, unchanged from the originals (each file in `assets/icons/` names its source repository, path
  and commit):
  - `com.system76.CosmicAppletTiling.On.svg`, `com.system76.CosmicAppletTiling.Off.svg` (tray icon) — from
    [pop-os/cosmic-applets](https://github.com/pop-os/cosmic-applets), part of the Pop Symbolic Icon Theme,
    CC BY-SA 4.0.
  - `com.system76.CosmicAppletTiling-symbolic.svg` (application, installer and Start menu icon, also the source of
    `cdwm.ico`) — from [pop-os/cosmic-applets](https://github.com/pop-os/cosmic-applets), GPL-3.0-only.
  - `window-stack-symbolic.svg` (stack tab bar) — from [pop-os/cosmic-icons](https://github.com/pop-os/cosmic-icons),
    CC BY-SA 4.0.
- **Tiling behaviour** ported from System76's [cosmic-comp](https://github.com/pop-os/cosmic-comp) (GPL-3.0).
- **Virtual desktop interop definitions** vendored from
  [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop) (MIT).

Details and attributions are in `THIRD-PARTY-NOTICES.md`. Full licence texts are in `LICENSES/`: `GPL-3.0-only.txt`,
`CC-BY-SA-4.0.txt` and `MIT.txt`.

## Licence

CosmicDWM's code is licensed under the GNU General Public License v3.0 (see `LICENSE`). The icons keep their own
licences listed above.
