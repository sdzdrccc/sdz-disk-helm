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

程序为固定 NTFS 卷建立一套可解释、可修改的存放规范，扫描目录识别应用归属与内容类型，再对照规范生成一份可审阅的整理方案。磁盘侧始终只读；系统管理侧的变更会先生成方案，经用户确认后执行，并在本机保留备份与撤销入口。

## 当前能力

**卷视图** — 枚举本机固定 NTFS 卷，展示容量、可用空间与用途建议；非固定卷、移动盘、网络盘不参与。

**目录识别** — 以目录级为主扫描，结合路径模式、目录特征与注册表线索判断归属，给出应用名称、内容类型（系统 / 应用 / 游戏 / 项目 / 缓存 / 用户数据 / 媒体 / 归档）与置信度。证据不足时保持"未知"，不硬猜。

**规范与方案** — 通过"磁盘允许类型矩阵"定义每块盘允许存放的内容类型；逐条说明目录是否符合规范、为什么不符合、建议移到哪里、执行前需要准备什么、失败后如何恢复。方案可导出为 Markdown 或 JSON。

**新电脑初始化** — 在新机器上按规范创建约定的空目录，只建目录，不改动任何已有内容。

**系统管理 · 启动项** — 列出注册表 Run/RunOnce、启动文件夹、登录/开机计划任务与自动启动服务（服务只读展示）；标出发布者、签名状态与需留意的项；禁用/启用先生成变更方案，执行前备份，可撤销。

**系统管理 · 右键菜单** — 列出资源管理器右键菜单中的 Shell 扩展与静态动词，按作用位置分类（文件、文件夹、文件夹空白处、桌面、磁盘、此电脑、回收站、库），标出来源与启用状态；支持按应用分组、组件缺失标记与残留项识别。

- 禁用 Shell 扩展只写入系统阻止表（按 CLSID），不移动、不删除原注册表项；禁用静态动词只写 `LegacyDisable`。
- 阻止表里存在、但注册表已无对应扩展的条目列为“残留项”，可一键清理。
- 启用/禁用会先生成变更方案，执行前备份，可撤销。

- 签名状态只认内嵌 Authenticode：界面显示“已签名（内嵌）/无内嵌签名/签名未知”，不检测 catalog。
- 风险标签使用“低 / 中 / 需留意”，无法判定时显示“未知”；“需留意”表示建议确认，不是病毒或木马判定，界面与报告不出现这类字样。
- 不删除启动项、不改命令行；只切换注册表 Run 的启用状态（RunOnce 只读展示）、启动文件夹项与登录/开机计划任务。

### 变更、备份与撤销

每次执行生成一个变更集，存放在 `%LOCALAPPDATA%\SdzDiskHelm\changes\<变更集 Id>`，逐条记录变更前后状态与备份：

- 注册表：保存原值；`StartupApproved` 额外保存原始二进制。撤销按字节写回，原本不存在的值在撤销时删除。
- 计划任务：备份任务 XML 与启用状态，撤销恢复启用状态（本期不改 XML 内容）。
- 页面上可“撤销上次变更”；可“锁定本次”使其不被自动清理（默认保留最近 20 个变更集）。
- 可将变更集导出为 Markdown（含依据与撤销说明）或 JSON（机器可读）；导出文件写到用户选择的位置。

## 安全边界

> [!IMPORTANT]
> **扫描只读，变更需确认。** 磁盘扫描、目录识别与安装包检查不修改系统；系统管理中的启用/禁用会先生成变更清单，用户确认后执行，并在本机保留备份与撤销入口。

- 系统变更只覆盖启动项：注册表 Run 的启用状态（RunOnce 只读展示）、启动文件夹、登录/开机计划任务；不删除启动项、不改命令行。
- 需要管理员权限的变更由同一个 `SdzDiskHelm.exe` 以 `--helper` 模式按需提权执行；提权进程不创建窗口，主程序日常运行保持普通权限。
- 所有扫描、规则判断与报告处理均在本机完成，默认无遥测。
- 不上传用户路径、文件名、扫描结果或诊断数据。
- 用户提供的规则包先经 JSON Schema 与安全校验，校验不通过整包拒绝，不静默跳过。

## 工作原理

<p align="center">
  <img src="assets/flow.svg" alt="流程：枚举固定卷 → 目录级扫描 → 规则匹配与归属 → 对照允许类型矩阵 → 生成整理方案 → 导出报告" width="640">
</p>

## 快速开始

环境要求：Windows 10 / 11 x64，.NET 10 SDK（含桌面运行时）。

本期验收环境为 Windows 11，Windows 10 未实测。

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
src/SdzDiskHelm.Windows   卷枚举、目录扫描、注册表/应用读取、启动项扫描、变更应用、本地存储
src/SdzDiskHelm.Helper    助手可执行项目（开发/手工验证用；发布包不单独分发）
src/SdzDiskHelm.App       WPF 壳与视图模型
tests/SdzDiskHelm.Tests   控制台自测
rules/                    内置规则包、JSON Schema 与示例
tools/build-icon.mjs      由 SVG 母版生成多帧 app.ico
```

</details>

## 构建与发布

- 主程序清单为 `asInvoker`；全机启动项和计划任务的变更由同一个 `SdzDiskHelm.exe --helper apply|undo --job <path>` 通过 `runas` 按需提权，主程序日常运行不要求管理员权限。
- 助手逻辑编译在主程序内，不再是独立的 framework-dependent 进程；自包含包和 FDD 包都只需分发 `SdzDiskHelm.exe` 与 `rules/`，不需要额外的助手文件或第二份运行时。
- 打包命令：自包含用 `dotnet publish src/SdzDiskHelm.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true`；FDD 用 `--self-contained false -p:PublishSingleFile=true`。`src/SdzDiskHelm.Helper` 只保留给开发与手工白名单验证，不进入发布包。

## 自测

测试是零依赖的控制台程序，不引入 xunit 或任何 NuGet 包；失败时返回非零退出码。

```bash
dotnet run --project tests/SdzDiskHelm.Tests/SdzDiskHelm.Tests.csproj
```

共 43 项，覆盖卷资格、规则包校验与危险内容拒绝、规则匹配与优先级、置信度、规范对照、规划器、导出结构、扫描统计与 Junction 跳过、初始化安全、规范存储往返，以及本次新增的启动项编解码与风险分级、变更白名单、变更存储与应用器、签名状态读取、启动项扫描、计划任务与服务只读读取、高权限助手协议、执行编排（用户范围/UAC 取消/中断恢复/撤销中断恢复）、变更报告导出。

## 应用图标

母版为矢量文件 `src/SdzDiskHelm.App/Assets/app-icon.svg`，10 帧（16–256 px）的 `app.ico` 由脚本生成：

```bash
node tools/build-icon.mjs            # 需要 sharp
node tools/build-icon.mjs --png out  # 同时导出各尺寸 PNG
```

## 许可

[MIT](LICENSE)
