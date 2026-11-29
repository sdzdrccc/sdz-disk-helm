# Sdz Disk Helm · Windows 磁盘治理

给本机固定磁盘建立一套清晰、可解释、可修改的存放规范：扫描各 NTFS 卷，按目录识别内容属于哪个应用、是什么类型，再生成一份可审阅的整理方案。**第一版只读：不迁移、不删除、不改系统设置、默认无遥测。**

## 它做什么

- 枚举本机固定 NTFS 卷，显示容量、可用空间与用途建议。
- 以目录级为主扫描，识别应用归属、内容类型（系统 / 应用 / 游戏 / 项目 / 缓存 / 用户数据 / 媒体 / 归档）与置信度。
- 对照"磁盘允许类型矩阵"判断每个目录是否符合规范，并说明为什么不符合。
- 生成整理方案并导出 Markdown（七问式说明）或 JSON，供人工决策。
- 新电脑模式可在确认后创建约定的空目录。

## 它不做什么

不做迁移执行、不删除文件、不建 Junction、不改权限与环境变量、不常驻监控、不管理移动盘/网络盘、不上传任何路径与扫描结果。

## 环境要求

- Windows 10 / 11 x64
- .NET 10 SDK（含桌面运行时）

## 构建与运行

```bash
dotnet build SdzDiskHelm.slnx -c Release
dotnet run --project src/SdzDiskHelm.App/SdzDiskHelm.App.csproj
```

> 如果双击 exe 弹"需要安装 .NET"，通常是 `DOTNET_ROOT` 指向了旧运行时目录；用 `dotnet run` 启动，或把 `DOTNET_ROOT` 指向完整的 .NET 安装目录。

## 自测

测试是一个零依赖的控制台程序（不依赖 xunit / NuGet），失败时返回非零退出码：

```bash
dotnet run --project tests/SdzDiskHelm.Tests/SdzDiskHelm.Tests.csproj
```

覆盖卷资格、规则包校验、规则匹配与优先级、置信度、规范对照、规划器、导出结构、扫描统计、初始化安全与规范存储往返。

## 规则与规范

- 内置规则包 `rules/builtin.rules.json` 内嵌进程序集；结构与示例见 `rules/schema/rulepack.schema.json`、`rules/examples/community.rules.example.json`。
- 用户/社区规则包放在 `%LOCALAPPDATA%\SdzDiskHelm\rules`，校验不通过整包拒绝，不静默跳过。
- 磁盘规范保存在 `%LOCALAPPDATA%\SdzDiskHelm\spec.json`，文件损坏时会先备份再重建。

## 目录结构

```
src/SdzDiskHelm.Core      领域模型、规则匹配、规范评估、规划与导出（无 UI 依赖）
src/SdzDiskHelm.Windows   卷枚举、目录扫描、注册表/应用读取、本地存储
src/SdzDiskHelm.App       WPF 壳与视图模型
tests/SdzDiskHelm.Tests   控制台自测
rules/                    内置规则包、JSON Schema 与示例
tools/build-icon.mjs      由 SVG 母版生成多帧 app.ico
```

## 应用图标

母版是 `src/SdzDiskHelm.App/Assets/app-icon.svg`，10 帧（16–256 px）的 `app.ico` 由脚本生成：

```bash
node tools/build-icon.mjs            # 需要 sharp
node tools/build-icon.mjs --png out  # 顺便导出各尺寸 PNG
```

## 许可

MIT
