# Mapify Continued community fork

Specter242 modified [Mapify Continued v2026.09.08](https://github.com/t0stiman/dv-mapify/tree/eae10bb6af83c87dbd42cfb9c59fddfdaf54afef)
by t0stiman and contributors, based on Mapify by Insprill and contributors.
The fork retains the Mapify mod ID and uses a distinct display name.
Automatic updates from the upstream feed are disabled.

## Changes from upstream

- **Mapify.dll** uses the current session when loading a map, handles sparse
  streaming grids, limits terrain work to the loaded map, and stops callbacks
  during unload. It supports authored speed limits, switch stands, custom
  booklets, stock shop displays and opt-in single-use locomotive spawners.
- **MapifyEditor.dll** adds export checks, water surfaces, turnout tools,
  custom map windows, and instanced grass and tree rendering. Rendering skips
  queued draws if Unity has already destroyed the required assets.
- **Mapify.Core.dll** is new. It contains engine-independent rules for
  placement, streaming, tracks, labels, shop displays and booklets.
- **Creation project** includes standalone vegetation shaders and the
  Unity terrain shaders described in the [Unity notice](PackageBuilder/Assets/Mapify/Shaders/TerrainEngine/LICENSE.txt).
- **Build and tests** include local dependency paths, a build script
  and a Core test suite. The upstream site deployment workflow is omitted.

The source and runtime retain the [Apache License 2.0](LICENSE).
Unity's terrain shaders retain their own copyright and MIT license.
