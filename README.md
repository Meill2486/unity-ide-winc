# Winc for Unity

English | [简体中文](README.zh-CN.md)

`com.meill2486.ide.winc` registers Winc as an external script editor in Unity. It supports opening scripts from the Project window, jumping to the target line and column from the Console, synchronizing C# project files, and keeping Unity cache exclusions in `.winc/config.json`.

## Requirements and Installation

- Unity Editor 2021.3+, with discovery and launching implemented for Windows, macOS, and Linux. Verified on Windows with Unity 2021.3 and 6000.3; macOS and Linux are covered by unit tests and remain awaiting real-machine verification.
- Winc 0.3.601+ (verified locally on Windows x64 with Winc 0.3.601).
- Visual Studio Editor 2.0.25+ (`com.unity.ide.visualstudio`), installed as a UPM dependency.

In Unity Package Manager, click `+` -> `Add package from git URL`, and enter `https://github.com/Meill2486/unity-ide-winc.git`. To pin to `0.1.0`, use `https://github.com/Meill2486/unity-ide-winc.git#v0.1.0`. Alternatively, copy the entire package into `Packages/com.meill2486.ide.winc/` so that `package.json` sits directly inside that directory.

## Selecting Winc

Open `Preferences > External Tools` and select `Winc` under `External Script Editor`. If your installation is not listed automatically, choose `Browse` to select it manually.

| Platform | Automatic Discovery Locations | Manual Browse Selection |
| --- | --- | --- |
| Windows | Reads `HKCU\Software\Microsoft\Windows\CurrentVersion\App Paths\winc.exe`, `HKCU\Software\DEEIX\winc` (`InstallDir`), and `HKLM` (64-bit and 32-bit) `App Paths\winc.exe`. Then probes `%LOCALAPPDATA%\Programs\winc\winc.exe`, `%ProgramW6432%\winc\winc.exe`, `%ProgramFiles%\winc\winc.exe`, Scoop (`apps\winc\current` and `shims`), and `PATH`. | Select the root `winc.exe` (Unity's Windows file browser filters `.exe`). If `bin\winc` or `bin\winc.cmd` is supplied via `PATH` or stored preference, the plugin automatically resolves it to `..\winc.exe`. `uninstall.exe`, `winc-pty.exe`, and `OpenConsole.exe` are rejected. |
| macOS | Probes `/Applications/winc.app`, `/Applications/Winc.app`, `~/Applications/winc.app`, `~/Applications/Winc.app`, `/usr/local/bin/winc`, and `/opt/homebrew/bin/winc`. | Select the `.app` bundle, `Contents/MacOS/winc`, or a non-script `winc` symlink/binary. Shell wrapper scripts starting with `#!` are rejected. |
| Linux | Probes `/usr/bin/winc`, `/usr/local/bin/winc`, and `~/.local/bin/winc`, accepting only native ELF binaries. | Select a native ELF `winc` binary, or an ELF-backed `Winc.AppImage` / `Winc-*.AppImage` / `Winc_*.AppImage` (case-insensitive). Shell wrapper scripts are rejected. |

## Opening Projects and Scripts

Each request invokes the Winc GUI executable once, letting Winc's built-in single-instance IPC route the request to the matching project window and bring it to the foreground. Opening a project passes the project root; opening a file attaches the resolved absolute file path (with optional 1-based line and column) in the same invocation:

```text
-- "<projectRoot>"
-- "<projectRoot>" "<resolvedPath>[:<line>[:<column>]]"
```

- `--` terminates Winc option parsing so project or file paths starting with `-` are never misinterpreted as CLI flags, while `:line[:column]` parsing remains active.
- Line and column values are attached only when within Winc's valid 1-based range (`1..999999999`), and column is attached only when line is also valid.
- Logical `Packages/<package>/...` paths are resolved via `PackageInfo.FindForAssetPath`, enabling navigation into package cache and local package sources.
- Only code and text extensions listed in `s_TextExtensions` (including C#, HLSL/GLSL/WGSL shaders, UXML, USS, assembly definitions, JSON, and Markdown) are handled by the plugin. Scenes, prefabs, `.asset` files, images, and models remain handled by Unity.

## Project Files, Workspace Exclusions, and C# Language Server

### `.csproj` / `.slnx` Generation and `.sln` Protection

The plugin reuses Visual Studio Editor's `SdkStyleProjectGeneration` to generate `.csproj` and `.slnx` files. When opening a project or script (after validating the executable and target file), a full sync runs if no solution exists yet; afterward, Unity asset changes trigger incremental sync. In `Preferences > External Tools`, you can toggle which package types generate `.csproj` files and click `Regenerate project files`. When Visual Studio Editor 2.0.28+ is installed, the `Player projects` toggle appears automatically.

If the target solution is `Game.slnx` and a same-named `Game.sln` already exists in the same directory, the plugin pauses all full and incremental sync calls to prevent Visual Studio Editor 2.0.27+ from deleting the existing `.sln`. Preferences displays the conflicting path and a single warning is logged to the Console, while script navigation continues to work. To switch to `.slnx`, back up and remove the `.sln` file, then click `Regenerate project files`.

When Winc is the active external editor, `WincProjectFilePostprocessor` rewrites `<LangVersion>latest</LangVersion>` in generated `.csproj` files to match Unity's C# compiler version (`9.0` on Unity 2021.3+), preventing external C# language servers from suggesting unsupported syntax.

### `.winc/config.json` Exclusions

Winc's default `files.exclude` does not hide Unity cache folders, so heavy compilation and import activity in `Library/` and `Temp/` can clutter Winc's file tree and file watcher. By default (`Sync .winc/config.json exclusions` enabled in `Preferences > External Tools`), the plugin incrementally appends Unity-generated folders (`Library/`, `Temp/`, `Obj/`, `obj/`, `Logs/`, `UserSettings/`, `.vs/`, `.vscode/`) and metadata/IDE files (`*.meta`, `*.csproj`, `*.sln`, `*.slnx`, etc.) to `<projectRoot>/.winc/config.json` without overwriting existing entries, JSONC comments, formatting, or UTF-8 BOM.

Note: Winc applies `files.exclude` to LSP Find References / Usages (while keeping Go to Definition intact). Because `Library/` is excluded by default, references inside `Library/PackageCache` are filtered out of Find References results. If you need package-cache references, disable the sync toggle in External Tools and remove `"Library/"` from `.winc/config.json`.

Known Winc 0.3.601 behavior: When Winc cold-starts from the command line (such as launching from Unity), restores a previously opened folder, or observes an external write to `.winc/config.json`, Winc does not immediately reload `files.exclude` for the file tree. If excluded folders (`Library/`, `Temp/`, etc.) or `*.meta` files are still visible, open `.winc/config.json` in Winc and press `Ctrl+S` (or reopen the folder inside Winc) to trigger a reload.

### External C# LSP and Known Boundaries

- Winc provides built-in syntax highlighting and lightweight symbol navigation for C# and shaders, but does not ship a built-in C# LSP server or DAP debugger (attaching breakpoints to Unity requires Visual Studio or Rider).
- For security reasons, Winc ignores `lsp.commands` in project-level `.winc/config.json`. To enable full C# semantic completion and diagnostics, install an external C# language server (such as `csharp-ls`) and configure it in your user-level Winc config (`%APPDATA%\winc\config.json` on Windows, `~/Library/Application Support/winc/config.json` on macOS, or `~/.config/winc/config.json` on Linux):

```json
{
  "lsp": {
    "enabled": true,
    "commands": {
      "csharp": "csharp-ls"
    }
  }
}
```

## Verification and EditMode Tests

1. With Winc selected, double-click a C# script in the Project window and verify Winc opens the matching project workspace and file without console window flash.
2. Double-click a Console log entry with a source location and verify the existing project window jumps to that line (and column if provided).
3. To run the package tests, add `"testables": ["com.meill2486.ide.winc"]` at the top level of your project's `Packages/manifest.json` (or append to an existing array), then open `Window > General > Test Runner > EditMode` to run all tests.

## License

This project is licensed under the MIT License. See [LICENSE](LICENSE) for details and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party notices.
