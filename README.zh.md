# Switch-SMAPI

[English](README.md) | [Русский](README.ru.md) | [Українська](README.uk.md) | **中文**

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Upstream SMAPI](https://img.shields.io/badge/upstream%20SMAPI-4.5.2-green.svg)](https://github.com/Pathoschild/SMAPI)
[![Target](https://img.shields.io/badge/target-Switch%20V2%20(Mariko)%20%7C%20HOS%2023.6.0-red.svg)](#目标环境)

> **Fork 说明**
> 本仓库是 [jackson-72811/Switch-Smapi](https://github.com/jackson-72811/Switch-Smapi) 的 fork，由
> [DreadLord025](https://github.com/DreadLord025/Switch-Smapi) 维护。项目最初针对 **Nintendo Switch V2
> (Mariko)** 主机、**23.6.0** 系统固件、**UltraNX 3.1 R4**（基于 Atmosphere 1.12.3）自制固件，以及
> **Stardew Valley 1.6.15.13**（Global `0100E65002BB8000` / Japan `01009DF004CBC000`）进行开发和测试。
> 现在它已被**重构为 [StardewMAPI-nx](https://github.com/DreadLord025/StardewMAPI-nx) 工具的内嵌插件**，
> 不再只是并行的 Atmosphere `exefs/subsdk9` 模块。详见[内嵌插件模式](#内嵌插件模式)。

## 为什么需要这个 fork

最初的 Switch-Smapi 试图把原生 ARM64 引导模块作为 `subsdk9` 注入，Hook Mono，并把 SMAPI 与托管 Mod
加载进 Switch 官方游戏进程。审计过程中我们证明：**Switch 版 Stardew Valley 1.6.15.13 由 Sickhead 的
BRUTE 编译为原生 C++，不包含 Mono 运行时或托管程序集**（进程内只有 `main` 和 `sdk` NSO）。在该版本上，
引导模块只能记录日志后安全退出，无法加载 SMAPI Mod。

本 fork 保留并改进了有价值的部分：

- 对原加载器的完整审计（修复约 20 个真实 Bug：纯文本 `main.npdm` 占位文件、错误的 MOD0 魔数、错误的
  代码页权限修改、损坏的托管构建与打包等）；
- 引入并编译 **SMAPI 4.5.2 上游公开 API**，生成兼容的 `StardewModdingAPI.dll` shim 以及原样编译的
  `SMAPI.Toolkit.CoreInterfaces.dll`；
- 原生 Hook 引擎、NPDM 修补器、打包/安装工具和文档；
- 供 StardewMAPI-nx 使用的**内嵌插件**接口。

如果要在 Switch 上真正运行 SMAPI Mod，请使用 **StardewMAPI-nx**：它使用你自己的桌面版 Stardew Valley
1.6.15.x 副本，通过 Mono AOT、MonoGame DesktopVK + Mesa NVK (Vulkan) 以及提前烘焙进去的 Mod 构建
homebrew NRO。本仓库为其提供内嵌 SMAPI 兼容层和 Mod 加载语义。

在 **StardewMAPI-nx 1.1.0（stable）** 中，内嵌层还包含脏跟踪 watchers、增量背包/箱子快照、更轻量的事件触发、重复模组错误节流（相同错误每 10 秒最多记录一次）以及可选的更新/处理器分析器。

## 目标环境

| 项目 | 值 |
|---|---|
| 主机 | Nintendo Switch V2 (Mariko) |
| 系统固件 | HOS 23.6.0 |
| CFW | UltraNX 3.1 R4（基于 Atmosphere 1.12.3，含 SDMMC 补丁） |
| 游戏 | Stardew Valley 1.6.15.13（Global `0100E65002BB8000`，Japan `01009DF004CBC000`） |
| 官方游戏构建 | BRUTE C++ `main`（build ID `e7f845093e8cbc68dacf011ccb620d66`） |

## 上游 SMAPI 4.5.2

上游 [SMAPI](https://github.com/Pathoschild/SMAPI) 标签 **4.5.2**（提交
`821167e5c511bf3a2d98f604e5e838561c469219`）已放入 `upstream/SMAPI/`，集成方式：

- `src/compat/SMAPI.Toolkit.CoreInterfaces/` 原样编译上游接口为 `SMAPI.Toolkit.CoreInterfaces.dll`（4.5.2.0）。
- `src/compat/StardewModdingAPI/` 编译上游 4.5.2 公开 API（`IModHelper`、`Mod`、`SButton`、
  `SemanticVersion`、`Translation`、事件、枚举、工具类）以及连接内部引擎的适配器；`0Harmony.dll` 来自
  上游 SMAPI 的运行时构建。
- `src/managed/SwitchSMAPI/` 为核心引擎（Mod 加载器、注册表、事件、输入、内容/数据/翻译、平台模拟、日志）。

## 主要修复

完整报告：[docs/AUDIT.md](docs/AUDIT.md)。重点：

- 删除无效的纯文本 `main.npdm` 占位文件（否则 Horizon 会拒绝启动游戏）。
- 修正 NPDM 修补器的偏移与 FsAccessFlag 位（已用 `npdmtool` 输出验证）。
- 修正 MOD0 魔数（`0x30444F4D`）、模块枚举与导出符号查找边界。
- 用 `svcMapProcessMemory` + 进程句柄的 RW 别名、缓存刷新和可重定位函数序言校验替换错误的
  `svcSetMemoryAttribute` 代码修补；跳板池移入 `.text`。
- 修复原生构建（`-fPIE`、`ELF2NSO`、动态重定位）和托管构建（XNA 引用、netstandard2.0 兼容层、
  `0Harmony.dll` 运行时拷贝）。
- 修复打包路径（`sdmc:/SMAPI/`），包含 `StardewModdingAPI.dll` / CoreInterfaces，生成安全发布 ZIP。
- 修复 Mod 依赖解析（循环/重复）、程序集解析器、路径校验、日志轮转、输入轮询、反射歧义、事件分配等。

## 仓库结构

```
Switch-Smapi/
├── atmosphere/                       Atmosphere 占位（仅 legacy 模式）
├── src/native/                       ARM64 C++ 引导模块（legacy Atmosphere 模块）
├── src/managed/SwitchSMAPI/          C# 核心引擎
├── src/compat/StardewModdingAPI/     SMAPI 4.5.2 兼容 shim
├── src/compat/SMAPI.Toolkit.CoreInterfaces/  上游核心接口
├── upstream/SMAPI/                   上游 SMAPI 4.5.2 源码
├── docs/AUDIT.md, ARCHITECTURE.md    审计报告与架构
├── tools/                            打包、安装、NPDM 修补工具
└── mods/SampleMod/                   示例 Mod
```

## 构建

需要 .NET SDK 8+（已在 10.0.401 测试）、Python 3、Docker 或 devkitPro devkitA64（原生构建）。

```bash
# 1. 获取编译用引用程序集（仅元数据）
python3 tools/fetch_reference_assemblies.py

# 2. 托管引擎 + SMAPI 4.5.2 兼容层
dotnet build src/managed/SwitchSMAPI.sln --configuration Release

# 3. 原生引导模块（Docker）
docker run --rm -v "$PWD/src/native:/work" -w /work devkitpro/devkita64:latest \
  bash -lc '. /etc/profile.d/devkit-env.sh && make -j4'

# 4. 可选：生成 ZIP（legacy Atmosphere 布局）
python3 tools/package_mod.py --version 1.0.0
```

完整说明及从自有 dump 生成 NPDM 见 [BUILDING.md](BUILDING.md)。

## 内嵌插件模式

在 **StardewMAPI-nx** 中，本仓库作为 git 子模块 `external/Switch-Smapi` 引入。内嵌模式使用：

- `StardewModdingAPI.dll`、`SMAPI.Toolkit.CoreInterfaces.dll`、`0Harmony.dll`、`Newtonsoft.Json.dll`；
- 清单/语义版本规则与 Mod 加载器语义；
- 供离线 IL 修补器使用的元数据（在 AOT 之前应用 Harmony 补丁）。

Atmosphere 专用部分（`src/native` subsdk9 引导、`main.npdm`、IPS 补丁生成器、`exefs` 布局、
`tools/package_mod.py` / `install.py`）在内嵌模式下**不再使用**，由 StardewMAPI-nx 启动器、Mono AOT
工具链和离线修补器替代。计划中的配置/导出说明见父仓库 `docs/research/switch-smapi-embedded.md`。

## 许可证

MIT — 见 [LICENSE](LICENSE)。引入的 SMAPI 保留其原始许可证（`upstream/SMAPI/LICENSE.txt`）。

## 致谢

特别感谢所有让这个项目成为可能的人：

- **Eric “ConcernedApe” Barone** 与 Stardew Valley 团队 —— 带来这款深受喜爱的游戏。
- **Pathoschild 与 SMAPI 贡献者** —— 带来原版 Stardew Modding API、文档、工具包和 Mod 生态。
- **Switch-Smapi 原作者（jackson-72811）** —— 提供最初的 Switch 移植框架与思路。
- **Sickhead Games** —— MonoGame 主机移植与 BRUTE 的作者；官方 Switch 版本基于他们的工作（本项目不使用其专有工具）。
- **MonoGame 团队** —— 开源框架与 DesktopVK/Vulkan 后端。
- **Atmosphere-NX 团队与 UltraNX (redraz)** —— 提供让 homebrew 与本项目研究成为可能的 CFW。
- **devkitPro、libnx、switch-tools、Mesa/NVK 与 SDL2 贡献者** —— 提供开源 homebrew 工具链。
- **Andreas Pardeike (pardeike) 与 Harmony/MonoMod 贡献者** —— 提供运行时修补库。
- **exelix11 (mono-nx) 与 JohnUzoka (mono-nx / terrabuilder-nx)** —— 证明可通过 Mono AOT 在 Switch homebrew 上运行 .NET 游戏。
- **StardewModders (mod-reference-assemblies)** —— 提供 CI 使用的引用程序集。
- Stardew Valley 与 Switch homebrew 社区的所有 Mod 作者和测试者。

感谢你们的辛勤付出！❤️
