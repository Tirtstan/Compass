# Changelog

This file lists the notable changes in each release. Versions follow [Semantic Versioning](https://semver.org/).

## [1.2.1] - 2026-12-28

### Fixed

- Added `[NoAutoStaticsCleanup]` under `UNITY_6000_7_OR_NEWER` on `SelectionNavigator` and `NavigationMaskDrawer` for Unity 6.7 lifecycle analyzer compliance (`UAL0010`/`UAL0013`) while preserving Unity 6.0+ compatibility.
- Updated `SelectionNavigatorEditor` to use the non-obsolete `FindObjectsByType<T>(FindObjectsInactive)` overload on Unity 6.7+.

### Changed

- Refreshed `README.md` with badges and companion package links to Sentinal and Input Hints.

## [1.2.0] - 2026-11-28

### Added

- **Fill Preferred Targets** in the Selection Navigator Inspector searches around the navigator and lists up to 3 targets per allowed direction, nearest first. **Empty Only** fills directions with no targets, and **Replace All** refills every direction. Targets visible with the navigator come first, then ones hidden on their own, so the list still works when a target is switched off.

### Changed

- The spatial search now measures the gap between the nearest edges and weights sideways gaps 1.5 times. A target in the same row or column beats a slightly closer one off to the side, and a target beside the navigator is never picked for up or down.
- A target that mostly overlaps the navigator, such as a button behind an open panel, is no longer picked as its neighbour.
- Moving into a scroll view from outside skips items its viewport hides. Moves inside the scroll view still reach rows scrolled out of view.

### Fixed

- The Scene view now draws links for navigators inside menus that are saved hidden. It treats the selected navigator's hidden parents as open, so links only disappear for targets that are hidden on their own.
- The Scene view only matches navigators against others in the same scene.

## [1.1.0] - 2026-11-10

### Changed

- **Project Settings > Compass** lists the named slots with their mask bit. You can rename any slot, add a name to the lowest empty slot, and remove a slot with its − button. Names must be unique, and undo works for every change.
- Compass now supports Unity 6.0 and later. It needed 6000.3 before.
- The README is shorter and has screenshots.

## [1.0.0] - 2026-11-08

### Added

- The `SelectionNavigator` component moves uGUI selection to the nearest target in up to 8 directions. Each direction has its own preferred targets and search angle, and priority settles ties.
- Wrapping selects the far end of a row or column along its long axis.
- `NavigationMask` has 32 slots. You name them in **Project Settings > Compass**.
- The Scene view draws each navigator's links, search cones and invalid targets, including in prefab mode.
- A focused `TMP_InputField` or `InputField` keeps its arrow keys while the player types.
