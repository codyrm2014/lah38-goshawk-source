# LAH-38 Goshawk: plugin source and releases

This repository has the C# plugin source (the Harmony patch behaviour code,
run under BepInEx) for the LAH-38 Goshawk, a custom light attack helicopter
addon for [Nuclear Option](https://store.steampowered.com/) built on the
Blueprinter mod framework. Packaged releases are published here too, so
source and release live in one place.

It's published to satisfy [NOMM](https://github.com/) (Nuclear Option Mod
Manager) catalog policy, which requires that any mod shipping a custom DLL
make that DLL's source open-source or source-available:

> "If your Mod contains custom DLL or Executable Files, those files Must Be
> Open-Source or Source-Available... Submission requests that do not comply
> will be denied."

## What's here

`LAH38.Goshawk/` has the full set of `.cs` files and the `.csproj` for the
BepInEx/Harmony plugin assembly (`codyrm2014.lah38goshawk`). This is the code
that patches game behaviour at runtime: AI helicopter handling, cockpit
instruments and MFD pages, weapon ballistics and salvo logic, and a
development-only telemetry overlay that's compiled out of release builds
unless you opt in.

Packaged releases are under [Releases](../../releases), built directly from
this repository's own commit history, so the version embedded in the shipped
DLL points at a commit you can check out here.

## Getting the packaged mod

Grab the latest `.zip` from [Releases](../../releases). It has the compiled
plugin DLL plus the Blueprinter `.nobp` blueprint and installs the same way
any Blueprinter addon does.

## Building

The project references the game's own managed assemblies and BepInEx/Harmony
in place (see `LAH38.Goshawk.csproj`) rather than vendoring or redistributing
them. To build it you need a local Nuclear Option install with BepInEx 5:

```
dotnet build -c Release -p:NuclearOptionDir="C:/path/to/Nuclear Option"
```

## License

See [`LICENSE`](./LICENSE).
