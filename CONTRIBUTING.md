# Contributing

## Build

Needs the .NET 10 SDK. Nothing else.

```
dotnet build EpiphyllumModLoader.slnx
```

## Test

```
dotnet test EpiphyllumModLoader.slnx
```

## The bundled 3DMigoto

`host/` is third-party software under the GPL v3, shipped verbatim. It is not ours to edit, reformat
or sanitize; if a binary needs to change, the change belongs upstream. Its `d3dx.ini` targets the
game by process *name*, so nothing is templated per install. See [host/NOTICE.md](host/NOTICE.md).

The app writes only to the installed copy, `3dmigoto\` beside the exe: it creates `Mods\`, sets the
three `d3dx.ini` keys that Settings owns, and replaces the build when the user updates 3DMigoto from
Settings. `host/d3dx.ini` is also embedded in `EpiphyllumModLoader.Core`, as the configuration an update
rebuilds `d3dx.ini` from.

## Publish a release build

Self-contained win-x64, then repacked into the release layout.

```
dotnet publish src/EpiphyllumModLoader.App/EpiphyllumModLoader.App.csproj -c Release -r win-x64 --self-contained true -o out/publish
dotnet run --project tools/PackRelease -- out/publish out/release
```

That yields `Epiphyllum Mod Loader.exe` alone at the root, every assembly under `app\`, and the bundled `3dmigoto\`
at the root beside the exe. The host must not land under `app\`: the app anchors it on the folder
holding the exe, and it is the folder a user opens to reach their mods.

Zip `out/release` before running it. A packed folder that has been launched has written its own
durable state into itself — `loader.lock`, `3dmigoto\Mods\`, `app_config.json` — which is right for
an install and wrong in a release zip.

Single-file is not an option: the folder *is* the app, since the host and the mod library live beside
the exe by design. Trimming stays off, because Avalonia resolves controls and themes reflectively and
a trimmed build drops types no static analysis can see.

## Code style

Follow whatever the file you are editing already does. There is no formatter to run and no style
config to satisfy; the tree is consistent enough to copy from.

Two habits the codebase keeps that are easy to miss:

- **Comments describe the code, not its history.** A comment earns its place by stating a
  constraint, an invariant, or a non-obvious why. It is not a changelog.
- **A disabled button says why.** Enablement and the reason shown on hover come from one function,
  so the two can never disagree.

## User-facing text

Text a user reads goes in a string catalog: `src/EpiphyllumModLoader.Core/Text/CoreStrings.resx` for Core,
`src/EpiphyllumModLoader.App/Text/Strings.resx` for the app. Add the string to the resx first, then read it through
the generated accessor (`CoreStrings.Name`, `Strings.Name`), and add its translation to the
`.zh-Hans.resx` beside it. Every entry carries a one-line comment; `params:` is left out when the text
has no `{0}` holes, and otherwise describes every one:

```
surface: <button|label|tooltip|status|error|confirmation|title|empty-state|note|other> · where: <window and control> · params: {0}=<meaning>; {1}=<meaning> · budget: <short|sentence|paragraph>
```

The accessors are generated and committed; regenerate the one whose resx you edited:

```
dotnet run --project tools/GenStrings -- src/EpiphyllumModLoader.Core/Text/CoreStrings.resx src/EpiphyllumModLoader.Core/Text/CoreStrings.cs EpiphyllumModLoader.Core CoreStrings EpiphyllumModLoader.Core.Text.CoreStrings
dotnet run --project tools/GenStrings -- src/EpiphyllumModLoader.App/Text/Strings.resx src/EpiphyllumModLoader.App/Text/Strings.cs EpiphyllumModLoader.App Strings EpiphyllumModLoader.App.Text.Strings
```

## Pull requests

Welcome, on one condition. Write the PR yourself.

Call it hypocritical if you want. But I want you to tell me - in your own words, not a computer's - what you changed and why.
