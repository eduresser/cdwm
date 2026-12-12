# Third-party notices

CosmicDWM is licensed under the GNU General Public License v3.0 (`LICENSE`). It includes or derives from the
third-party works below. Full licence texts are in `LICENSES/`.

## MScholtes/VirtualDesktop — MIT

- Source: <https://github.com/MScholtes/VirtualDesktop>
- Used in: `src/Cdwm.Platform.Windows/VirtualDesktops/` — the undocumented virtual desktop COM interface definitions
  (interface and class ids, method order) are adapted from `VirtualDesktop.cs` (version 1.21, Windows 10) and
  `VirtualDesktop11-24H2.cs` (version 1.21, Windows 11 24H2 and later). Each adapted file carries a one-line source
  note at the top.
- Changes: rewritten for .NET 10 built-in COM interop; application views and HSTRINGs passed as raw pointers; only
  the members CosmicDWM uses (and the vtable slots before them) are kept; wrapped in CosmicDWM's own backend, retry and
  polling code.

```text
MIT License

Copyright (c) 2017 Markus Scholtes

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## COSMIC icons (System76) — CC BY-SA 4.0 and GPL-3.0-only

Originals in `assets/icons/`, unmodified apart from a header comment naming the source repository, path and commit.

| File | Source | Licence |
|---|---|---|
| `com.system76.CosmicAppletTiling.On.svg`, `com.system76.CosmicAppletTiling.Off.svg` | [pop-os/cosmic-applets](https://github.com/pop-os/cosmic-applets) (Pop Symbolic Icon Theme) | CC BY-SA 4.0 (`LICENSES/CC-BY-SA-4.0.txt`) |
| `com.system76.CosmicAppletTiling-symbolic.svg` (and the generated `cdwm.ico`) | [pop-os/cosmic-applets](https://github.com/pop-os/cosmic-applets) | GPL-3.0-only (`LICENSES/GPL-3.0-only.txt`) |
| `window-stack-symbolic.svg` | [pop-os/cosmic-icons](https://github.com/pop-os/cosmic-icons) | CC BY-SA 4.0 (`LICENSES/CC-BY-SA-4.0.txt`) |

Copyright System76, Inc.

## cosmic-comp (System76) — GPL-3.0

- Source: <https://github.com/pop-os/cosmic-comp>
- Used in: the tiling behaviour (tree, layout, navigation, stacks) is ported from cosmic-comp and from KOSMIC's
  refinements of it (<https://github.com/eduresser/kosmic>). No source files are copied verbatim.
