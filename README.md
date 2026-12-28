# Compass

<p>
  <img alt="Unity 6.0+" src="https://img.shields.io/badge/Unity-6.0%2B-black?logo=unity">
  <img alt="uGUI" src="https://img.shields.io/badge/UI-uGUI-5b6ee1">
  <a href="LICENSE.md"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-lightgrey"></a>
</p>

**Spatial selection navigation for uGUI in Unity 6.** Add a `SelectionNavigator` to your buttons and a d-pad, stick, or arrow key selects the nearest target in that direction — no brittle explicit navigation graphs to rewire whenever layouts move or resize.

![Scene view showing the selected button's navigation links](Documentation~/images/scene-gizmos.png)

## Why Compass

- **Geometry over wiring.** Measures nearest-edge gaps and weights sideways offsets so rows and columns feel natural even when items resize or spawn dynamically.
- **Per-direction overrides.** Add ordered **Preferred Targets**, tune **Search Angle** cones, enable **8-way diagonal** moves, or wrap along a list's long axis.
- **Mask isolation.** Assign 32 named mask slots in **Project Settings › Compass** so popups never steal focus from menus behind them.
- **Live Scene gizmos.** Inspect preferred (solid), spatial (dotted), and wrap links right in the Scene view — even inside hidden menus and prefabs.

## Install

In **Window › Package Manager › + › Install package from git URL**:

```text
https://github.com/Tirtstan/Compass.git
```

Append a release tag (for example `#v1.2.1`) to pin a version.

## Quick Start

1. Make sure your scene has an `EventSystem` with an input module.
2. Add **Compass › Selection Navigator** to each uGUI `Selectable` that takes part in navigation (Compass sets `Selectable.navigation` to `None` so Unity's built-in navigation doesn't fight it).
3. Name your mask slots in **Edit › Project Settings › Compass** (saved in `ProjectSettings/CompassSettings.asset`), then pick them on each navigator.

![Selection Navigator Inspector](Documentation~/images/inspector.png)

- **Directions** — toggle which of the 8 directions are active and which wrap around the sibling list.
- **Preferred Targets & Fill** — list explicit targets tried before spatial search, or click **Fill Preferred Targets** (**Empty Only** / **Replace All**) to populate up to 3 nearby targets per direction.
- **Search Angle & Priority** — tune per-direction cones (`0` disables spatial search for that direction) and break distance ties with **Priority**.

![Compass project settings](Documentation~/images/project-settings.png)

## Scripting

```csharp
using Compass;

confirm.ReplacePreferredTargets(SelectionNavigationDirection.Down, new[] { cancel });
confirm.SetSearchAngle(SelectionNavigationDirection.Right, 20f);
confirm.AllowedDirections = SelectionNavigationDirection.All;

SelectionNavigator next = confirm.FindTarget(SelectionNavigationDirection.Down);
```

## Companion Packages

- **[Sentinal](https://github.com/Tirtstan/Sentinal)** — layered menus, Back routing, focus memory, tabs, action maps, and local-player UI (uGUI & UI Toolkit).
- **[Input-Hints](https://github.com/Tirtstan/Input-Hints)** — device-aware input prompt glyphs for UI Toolkit, uGUI, TextMeshPro, and SpriteRenderer.

## License

[MIT](LICENSE.md) © Tirt
