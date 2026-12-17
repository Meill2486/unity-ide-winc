# Winc for Unity

[English](README.md) | 简体中文

`com.meill2486.ide.winc` 将 Winc 注册为 Unity 的外部脚本编辑器。支持从 Project 窗口打开脚本、从 Console 跳转到指定行号和列号、同步 C# 工程文件，并按需在 `.winc/config.json` 中维护 Unity 缓存排除规则。

## 环境与安装

- Unity Editor 2021.3+，内置 Windows、macOS 和 Linux 三平台发现与启动实现。已在 Windows 上通过 Unity 2021.3 与 6000.3 实测验证；macOS 和 Linux 已通过单元测试覆盖，仍待真机验证。
- Winc 0.3.601+（已在 Windows x64 上通过 Winc 0.3.601 完成本地实测）。
- Visual Studio Editor 2.0.25+（`com.unity.ide.visualstudio`），由 Unity Package Manager（UPM）作为依赖安装。

在 Package Manager 的 `+` 菜单选择 `Add package from git URL`，输入 `https://github.com/Meill2486/unity-ide-winc.git`。要固定到 `0.1.0`，使用 `https://github.com/Meill2486/unity-ide-winc.git#v0.1.0`。也可以将整个包复制到项目的 `Packages/com.meill2486.ide.winc/`，使 `package.json` 直接位于该目录下。

## 选择 Winc

打开 `Preferences > External Tools`，在 `External Script Editor` 中选择 `Winc`。如果安装位置未出现在列表中，选择 `Browse` 手动指定。

| 平台 | 自动发现位置 | Browse 手动选择 |
| --- | --- | --- |
| Windows | 读取 `HKCU\Software\Microsoft\Windows\CurrentVersion\App Paths\winc.exe`、`HKCU\Software\DEEIX\winc`（`InstallDir`）以及 `HKLM`（64 位与 32 位）的 `App Paths\winc.exe`；随后依次检查 `%LOCALAPPDATA%\Programs\winc\winc.exe`、`%ProgramW6432%\winc\winc.exe`、`%ProgramFiles%\winc\winc.exe`、Scoop（`apps\winc\current` 与 `shims`）及 `PATH`。 | 请选择安装根目录的 `winc.exe`（Unity Windows 文件对话框默认筛选 `.exe`）。若通过 `PATH` 或既有配置传入了 `bin\winc` 或 `bin\winc.cmd`，插件会自动解析到上级的 `..\winc.exe`。`uninstall.exe`、`winc-pty.exe`、`OpenConsole.exe` 会被拒绝。 |
| macOS | 依次检查 `/Applications/winc.app`、`/Applications/Winc.app`、`~/Applications/winc.app`、`~/Applications/Winc.app`、`/usr/local/bin/winc` 和 `/opt/homebrew/bin/winc`。 | 选择 `.app` 应用包、`Contents/MacOS/winc` 或非脚本的 `winc` 可执行文件/符号链接。以 `#!` 开头的 shell 包装脚本不受支持。 |
| Linux | 依次检查 `/usr/bin/winc`、`/usr/local/bin/winc`、`~/.local/bin/winc`，只识别带 ELF 文件头的原生程序。 | 选择名为 `winc` 的原生 ELF 程序，或带 ELF 文件头的 `Winc.AppImage`、`Winc-*.AppImage`、`Winc_*.AppImage`（名称不区分大小写）。Shell 包装脚本不受支持。 |

## 打开项目和脚本

每次请求只调用一次 Winc 图形程序，由 Winc 内置的单实例 IPC 将请求转交到对应的项目窗口并置顶显示。打开项目时传入项目根目录；打开文件时在同一次调用中附上文件的绝对路径及可选的 1-based 行号与列号：

```text
-- "<projectRoot>"
-- "<projectRoot>" "<resolvedPath>[:<line>[:<column>]]"
```

- `--` 用于结束 Winc 的选项解析，避免以 `-` 开头的目录或文件名被误判为命令行选项，同时保留 `:行[:列]` 解析能力。
- 只有行号处于 Winc 有效正整数范围（`1..999999999`）时才会附加行号，同时提供有效列号时才会附加列号。
- 对于 `Packages/<包名>/...` 逻辑路径，插件通过 `PackageInfo.FindForAssetPath` 解析物理目录，支持跳转到包缓存与本地包源码。
- 插件只接管 `s_TextExtensions` 列出的代码和文本文件（包括 C#、HLSL/GLSL/WGSL 着色器、UXML、USS、程序集定义、JSON 和 Markdown）。`.unity`、`.prefab`、`.asset`、图片和模型等资源继续由 Unity 处理。

## 工程文件、工作区排除与 C# 语言服务

### `.csproj` / `.slnx` 生成与 `.sln` 防删保护

插件复用 Visual Studio Editor 的 `SdkStyleProjectGeneration` 生成 `.csproj` 和 `.slnx`。打开项目或脚本时（先校验可执行文件与目标文件存在），若缺少解决方案会触发一次完整生成；生成后，Unity 资源变更会自动触发增量同步。在 `Preferences > External Tools` 中可选择需要生成工程文件的包类型，并点击 `Regenerate project files` 手动重建。安装 Visual Studio Editor 2.0.28+ 后，面板会自动显示 `Player projects` 选项。

如果目标解决方案是 `Game.slnx` 且同目录已存在同名 `Game.sln`，插件会在所有同步入口暂停完整与增量同步，避免 Visual Studio Editor 2.0.27+ 删除已有 `.sln`。Preferences 会显示冲突路径并在 Console 输出一次警告，但脚本跳转不受影响。如需切换到 `.slnx`，请先备份并移走 `.sln` 文件，再点击 `Regenerate project files`。

当当前外部编辑器为 Winc 时，`WincProjectFilePostprocessor` 会将生成的 `.csproj` 中的 `<LangVersion>latest</LangVersion>` 替换为 Unity 实际对应的 C# 版本（Unity 2021.3+ 为 `9.0`），避免外部 C# 语言服务提示 Unity 编译器不支持的新语法。

### `.winc/config.json` 排除规则同步

Winc 默认的 `files.exclude` 不含 Unity 缓存目录，编译和资源导入时的海量文件变动会影响侧栏整洁度与目录监视器。插件默认启用 `Preferences > External Tools` 中的 `Sync .winc/config.json exclusions` 选项，以增量方式将 Unity 生成目录（`Library/`、`Temp/`、`Obj/`、`obj/`、`Logs/`、`UserSettings/`、`.vs/`、`.vscode/`）与元数据/临时工程文件（`*.meta`、`*.csproj`、`*.sln`、`*.slnx` 等）追加到 `<projectRoot>/.winc/config.json`，完整保留已有用户条目、JSONC 注释、格式与 UTF-8 BOM。

注意：Winc 的 LSP「查找引用 / 用法」会遵循 `files.exclude`（「跳转定义」不受影响）。因此默认排除 `Library/` 会使 `Library/PackageCache` 中的引用不出现在查找引用结果中。如果你需要检索包缓存内的引用，可在 External Tools 关闭该开关，并手动从 `.winc/config.json` 移除 `"Library/"`。

Winc 0.3.601 已知行为：通过命令行冷启动 Winc（例如从 Unity 首次启动）、重启恢复上次目录，或外部程序写入 `.winc/config.json` 时，Winc 不会自动重新加载 `files.exclude`。若侧栏仍显示 `Library/`、`Temp/` 或 `*.meta`，在 Winc 中打开 `.winc/config.json` 并按一次 `Ctrl+S`（或在 Winc 内重新打开该目录）即可立即生效。

### 外部 C# LSP 与能力边界说明

- Winc 内置 C# 与着色器语法高亮及轻量词法跳转，但未内置 C# LSP 服务器，也无内置 DAP 调试器（断点附加调试 Unity 需配合 Visual Studio 或 Rider）。
- 出于安全限制，Winc 会忽略项目级 `.winc/config.json` 中的 `lsp.commands`。如需完整 C# 语义补全与诊断，请安装外部 C# 语言服务器（例如 `csharp-ls`），并在用户级 Winc 配置中手动启用（Windows：`%APPDATA%\winc\config.json`；macOS：`~/Library/Application Support/winc/config.json`；Linux：`~/.config/winc/config.json`）：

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

## 验证与 EditMode 测试

1. 选中 Winc 后，在 Project 窗口双击 C# 脚本，确认 Winc 无黑窗闪烁地打开对应项目工作区和文件。
2. 双击 Console 中带源文件位置的日志或报错，确认已有项目窗口跳到对应行（及列）。
3. 要运行包内测试，在测试工程的 `Packages/manifest.json` 顶层加入 `"testables": ["com.meill2486.ide.winc"]`（已有 `testables` 时仅追加包名），打开 `Window > General > Test Runner > EditMode` 运行全部测试。

## 开源协议

本项目采用 MIT 协议。许可全文见 [LICENSE](LICENSE)，第三方版权与许可声明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
