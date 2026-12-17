# Changelog

All notable changes to this package are documented here. The format follows [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/).

## [0.1.0] - 2026-12-17

### Added

- Registered Winc as a Unity external script editor, with automatic installation discovery and manual executable selection on Windows, macOS, and Linux, including automatic normalization of Windows `bin\winc` and `bin\winc.cmd` wrappers to the root `winc.exe`.
- Added single-call project and file opening using `-- "<projectRoot>" "<file>[:<line>[:<column>]]"`, with 1-based line and column validation, Unity package path resolution, and text/code file extension filtering.
- Integrated Visual Studio Editor's SDK-style generation of `.csproj` and `.slnx` files, with incremental sync, package selection, manual regeneration, and same-named `.sln` conflict protection across all sync entry points.
- Added optional project-level `.winc/config.json` `files.exclude` incremental sync (preserving comments, formatting, UTF-8 BOM, and existing user entries) and a `<LangVersion>latest</LangVersion>` postprocessor for Winc.
- Added EditMode tests covering discovery, launch arguments, package paths, project sync and `.sln` conflict protection, `.winc/config.json` merging, and `<LangVersion>` rewriting.
