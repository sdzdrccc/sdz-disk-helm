<h1 align="center">
  <img src="src/SdzDiskHelm.App/Assets/app-icon.svg" width="44" alt="Sdz Disk Helm 图标"> Sdz Disk Helm
</h1>

<p align="center">Windows 磁盘治理 · 规范、扫描与可审阅的整理方案</p>

<p align="center">
  <img alt="Windows 10 / 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-2563eb?logo=windows&logoColor=white">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4?logo=dotnet&logoColor=white">
  <img alt="WPF" src="https://img.shields.io/badge/UI-WPF-2f6bff">
  <img alt="License MIT" src="https://img.shields.io/badge/license-MIT-0e9f6e">
  <img alt="Read-only scan" src="https://img.shields.io/badge/scan-read--only-6b7688">
</p>

大多数 Windows 清理工具处理的是"删掉已经产生的垃圾"。Sdz Disk Helm 先解决更前置的问题：**这台机器的每块盘应该放什么，某个目录到底属于哪个应用、能不能动。**

程序为固定 NTFS 卷建立一套可解释、可修改的存放规范，扫描目录识别应用归属与内容类型，再对照规范生成一份可审阅的整理方案。第一版只读：扫描、判断、出方案，不替用户动手。

## 当前能力

**卷视图** — 枚举本机固定 NTFS 卷，展示容量、可用空间与用途建议；非固定卷、移动盘、网络盘不参与。

**目录识别** — 以目录级为主扫描，结合路径模式、目录特征与注册表线索判断归属，给出应用名称、内容类型（系统 / 应用 / 游戏 / 项目 / 缓存 / 用户数据 / 媒体 / 归档）与置信度。证据不足时保持"未知"，不硬猜。

**规范与方案** — 通过"磁盘允许类型矩阵"定义每块盘允许存放的内容类型；逐条说明目录是否符合规范、为什么不符合、建议移到哪里、执行前需要准备什么、失败后如何恢复。方案可导出为 Markdown 或 JSON。

**新电脑初始化** — 在新机器上按规范创建约定的空目录，只建目录，不改动任何已有内容。

## 安全边界

> [!IMPORTANT]
> **第一版只读。** 不迁移文件、不删除文件、不改环境变量、不创建 Junction、不改权限、不常驻监控、不拦截应用写入。

- 所有扫描、规则判断与报告处理均在本机完成，默认无遥测。
- 不上传用户路径、文件名、扫描结果或诊断数据。
- 用户提供的规则包先经 JSON Schema 与安全校验，校验不通过整包拒绝，不静默跳过。

## 工作原理

```mermaid
flowchart LR
    A["枚举固定 NTFS 卷"] --> B["目录级扫描"]
    B --> C["规则匹配：归属与内容类型"]
    C --> D["对照允许类型矩阵"]
    D --> E["生成整理方案"]
    E --> F["导出 Markdown / JSON"]
```

## 快速开始

环境要求：Windows 10 / 11 x64，.NET 10 SDK（含桌面运行时）。

```bash
git clone https://github.com/sdzdrccc/sdz-disk-helm.git
cd sdz-disk-helm

dotnet build SdzDiskHelm.slnx -c Release
dotnet run --project src/SdzDiskHelm.App/SdzDiskHelm.App.csproj
```

> 若直接双击 exe 提示"需要安装 .NET"，通常是 `DOTNET_ROOT` 指向了旧运行时目录。用上面的 `dotnet run` 启动，或将 `DOTNET_ROOT` 指向完整的 .NET 安装目录。

## 规则与数据

| 内容 | 位置 |
|---|---|
| 内置规则包 | 编译进程序集（源文件 `rules/builtin.rules.json`） |
| 规则包结构 | `rules/schema/rulepack.schema.json` |
| 社区规则示例 | `rules/examples/community.rules.example.json` |
| 用户规则包目录 | `%LOCALAPPDATA%\SdzDiskHelm\rules` |
| 磁盘规范 | `%LOCALAPPDATA%\SdzDiskHelm\spec.json` |

磁盘规范为版本化 JSON；文件损坏时会先备份为 `spec.json.broken-<时间戳>` 再重建，不覆盖原始内容。

## 目录结构

<details>
<summary>展开</summary>

```
src/SdzDiskHelm.Core      领域模型、规则匹配、规范评估、规划与导出（无 UI 依赖）
src/SdzDiskHelm.Windows   卷枚举、目录扫描、注册表/应用读取、本地存储
src/SdzDiskHelm.App       WPF 壳与视图模型
tests/SdzDiskHelm.Tests   控制台自测
rules/                    内置规则包、JSON Schema 与示例
tools/build-icon.mjs      由 SVG 母版生成多帧 app.ico
```

</details>

## 自测

测试是零依赖的控制台程序，不引入 xunit 或任何 NuGet 包；失败时返回非零退出码。

```bash
dotnet run --project tests/SdzDiskHelm.Tests/SdzDiskHelm.Tests.csproj
```

共 12 项，覆盖卷资格、规则包校验与危险内容拒绝、规则匹配与优先级、置信度、规范对照、规划器、导出结构、扫描统计与 Junction 跳过、初始化安全、规范存储往返。

## 应用图标

母版为矢量文件 `src/SdzDiskHelm.App/Assets/app-icon.svg`，10 帧（16–256 px）的 `app.ico` 由脚本生成：

```bash
node tools/build-icon.mjs            # 需要 sharp
node tools/build-icon.mjs --png out  # 同时导出各尺寸 PNG
```

## 许可

[MIT](LICENSE)
