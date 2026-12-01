# MEMORY.md — sdz-disk-helm 项目长期约定

## 交付与打包

- ★ **只出 `SdzDiskHelm.exe` 本体**，不打 zip、不打自包含包（2026-12-01 大人确认两次：先「只要 fdd 安装包」，再「只要出 exe 文件」）。
- 发布命令：
  `dotnet publish src/SdzDiskHelm.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/win-x64-fdd`
  产物即 `publish/win-x64-fdd/SdzDiskHelm.exe`（单文件）。
- ★ **exe 独立可运行**，已实测：空目录只放 exe 也能正常启动；`rules/` 只是 schema 与示例，供规则作者参考，运行不依赖。
- 发布后删掉输出目录里的 `*.pdb`（调试符号，不进交付）。
- ★ **先提交代码，再 publish**：exe 的 ProductVersion 会写入 git 提交号，未提交或增量编译会带旧 hash。
  必要时 `dotnet clean` + 删 `src/SdzDiskHelm.App/obj/Release/net10.0-windows/win-x64` 再发。
- FDD 形态依赖目标机安装 .NET 10 Desktop Runtime。

## 版本

- 语义化递增，按功能批次走：0.4.0（启动项重排 + 右键菜单）→ 0.4.1（按应用分组）→ 0.4.2（图标 + 行内详情）。

## 技术约定

- MangoDisk（Tauri 2 + Rust + Vue 3，**GPL-3.0**）只借信息架构与交互，**不复制代码**，避免 MIT 被传染。
- 所有系统变更走 ChangeSet：确认 → 备份 → 执行 → 可撤销；Shell 扩展禁用只写 `Shell Extensions\Blocked`，静态动词只写 `LegacyDisable`，不动原注册表项。
