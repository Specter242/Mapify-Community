# Mapify Continued · Community fork

Specter242 modified [Mapify Continued v2026.09.08](https://github.com/t0stiman/dv-mapify/tree/eae10bb6af83c87dbd42cfb9c59fddfdaf54afef)
by t0stiman and contributors, based on [Mapify by Insprill and contributors](https://github.com/Insprill/dv-mapify).
This independent source fork shares reusable changes for creating and
loading custom maps in Derail Valley.

The [change summary](CHANGES.md) describes the runtime, editor, and Core
library. Highlights include sparse streaming grids, instanced vegetation,
custom turnouts, map windows, and interactive switch books. The
[upstream documentation](https://t0stiman.github.io/dv-mapify/) covers
the basics of map creation.

## Scope

This is a source preview for developers. It contains a selection of changes
and standalone vegetation shaders. It does not reproduce a particular
map's bundled runtime. No custom map, game installation, or external mod
is included. The upstream maintainers do not distribute or support this fork.

The fork retains the `Mapify` mod ID for serialized content. Do not install
it alongside another Mapify build or replace a map's required version.
Use a separate test installation and a fresh save for experiments.

## Build and test

With the .NET 10 SDK, run the engine-independent tests from the repository root.

```sh
dotnet test tests/Mapify.Core.Tests -c Release
```

To compile the runtime and editor, install Derail Valley, Unity Mod
Manager, and Unity 2019.4.40f1. Run `bash scripts/build.sh` with Python 3
available. The script stages files locally and leaves installed mods alone.
See the [build guide](docs/src/contributing/building.md) for paths and outputs.

## Credits and license

Keep the [Apache 2.0 license](LICENSE) and the change notices with the
source. The [Unity terrain shaders](PackageBuilder/Assets/Mapify/Shaders/TerrainEngine/LICENSE.txt)
have their own MIT notice. Upstream credits for Arkham Interactive's
Bezier Curve Editor and Pomax's Bézier library remain in the source.
