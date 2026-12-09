# LAH-38 Goshawk — Plugin Source

This repository contains **only the C# plugin source** (the Harmony-patch
behaviour code, run under BepInEx) for the **LAH-38 Goshawk**, a custom light
attack helicopter addon for [Nuclear Option](https://store.steampowered.com/),
built on the Blueprinter mod framework.

It is published to satisfy [NOMM](https://github.com/) (Nuclear Option Mod
Manager) catalog policy, which requires that any mod shipping a custom DLL
make that DLL's source open-source or source-available:

> "If your Mod contains custom DLL or Executable Files, those files Must Be
> Open-Source or Source-Available... Submission requests that do not comply
> will be denied."

## What's here

- `LAH38.Goshawk/` — the full set of `.cs` files and the `.csproj` for the
  BepInEx/Harmony plugin assembly (`codyrm2014.lah38goshawk`). This is the
  code that patches game behaviour at runtime: AI helicopter handling,
  cockpit instruments/MFD pages, weapon ballistics and salvo logic, and a
  development-only telemetry overlay (compiled out of release builds unless
  explicitly opted in).

## What's NOT here (maintained privately)

- The 3D model, materials, and the Unity-side authoring/build pipeline that
  produces the aircraft's `.nobp` blueprint.
- The full day-by-day development history, design dockets, and internal
  test/deploy tooling. Code comments in this source do reference some of
  that internal process (ticket IDs, internal doc filenames, internal test
  script names) as provenance for *why* a given patch exists; those
  referenced documents and scripts are not included in this repository.

## Getting the packaged mod

The built, installable release (`.zip`) is published separately at
[`codyrm2014/nuclear-option-goshawk-releases`](https://github.com/codyrm2014/nuclear-option-goshawk-releases).
This source repository exists for auditability/compliance, not as the
distribution channel.

## Building

The project references the game's own managed assemblies and BepInEx/Harmony
in place (see `LAH38.Goshawk.csproj`), rather than vendoring or redistributing
them. To build you need a local Nuclear Option install with BepInEx 5
installed:

```
dotnet build -c Release -p:NuclearOptionDir="C:/path/to/Nuclear Option"
```

## License

See [`LICENSE`](./LICENSE).
