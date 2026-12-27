# Building the community fork

Specter242 updated these instructions for the community build.

## Core tests

Install the .NET 10 SDK. From the repository root, run the tests with
`dotnet test tests/Mapify.Core.Tests -c Release`. NuGet restores the test
dependencies. The tests run without a game or Unity installation.

## Runtime and editor

Use Bash, Python 3 and the .NET 10 SDK. Install Derail Valley with
Unity Mod Manager and the Unity 2019.4.40f1 editor. The build reads the
managed assemblies directly from those installations.

Run `bash scripts/build.sh` from the repository root. The default paths
are `$HOME/.local/share/Steam/steamapps/common/Derail Valley` and
`$HOME/Unity/Hub/Editor/2019.4.40f1/Editor`. To override both, pass
the directory containing the game executable and the directory containing
the Unity editor executable.

```sh
bash scripts/build.sh \
  "-p:DvInstallDir=/path/to/Derail Valley" \
  "-p:UnityInstallDir=/path/to/2019.4.40f1/Editor"
```

The script compiles the authoring assemblies with `UNITY_EDITOR` defined,
then builds the runtime without that symbol.

| Location | Contents |
| --- | --- |
| `build/runtime/` | Mapify, MapifyEditor and Mapify.Core DLLs, metadata, locale, license and change summary |
| `build/editor/` | Editor build of MapifyEditor.dll |
| `PackageBuilder/Assets/Mapify/Scripts/` | Editor build of MapifyEditor.dll and BezierCurves.dll for the Unity project |

The two MapifyEditor DLLs have different dependencies. Keep each in its
own output. Building does not start Unity, export a creation package,
install a mod, or launch the game.
