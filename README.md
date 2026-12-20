# ETool

Elipese Tool Gallery — 一个基于 WinUI 3 的 Windows 桌面小工具箱。所有工具都是随应用发布的内置能力，不加载外部插件。

## 内置工具

| 分类 | 工具 | 能力 |
| --- | --- | --- |
| 开发人员工具 | JSON → C# 实体类转换器 | 可配置命名、注释、命名空间等选项，从 JSON 生成 C# 实体类，支持读写文件 |
| 开发人员工具 | 进制转换器 | 2 / 8 / 10 / 16 进制互转，任意精度整数，结果可分别复制 |
| 开发人员工具 | 图片格式转换器 | 选择或粘贴图片，预览后转换为 PNG / JPEG / BMP / TIFF 并另存 |
| Windows 体验 | Windows 体验整理 | 按类别关闭 Windows 的推荐内容、提示和个性化体验；共 9 项，操作 HKCU 的 12 个 DWORD 值，可逐项关闭或恢复 |

工具入口包括首页卡片、侧栏分类与全局搜索。界面支持浅色 / 深色主题以及简体中文 / English。

## 环境与构建

- Windows 10 版本 1809（build 17763）或更高
- .NET 10 SDK
- Windows App SDK 2.7.2、WinUI 3、CommunityToolkit.Mvvm

```powershell
# 默认 Debug x64
.\build.ps1 -Version 0.1.0 -Configuration Debug

# Release（可选 -Clean）
.\build.ps1 -Version 0.1.0 -Configuration Release -Clean

# 单元测试（纯逻辑项目）
dotnet test .\EliTool.Tests\EliTool.Tests.csproj -c Debug
```

`build.ps1` 默认限制构建资源：进程降到 BelowNormal，单 MSBuild 节点（`-m:1`），关闭共享编译与节点复用，并设置 `DOTNET_PROCESSOR_COUNT=2`。建议始终通过该脚本构建，避免编译抢满 CPU。

本地开发运行使用 loose 包注册（路径以 Debug x64 为例）：

```powershell
Add-AppxPackage -Register .\EliTool\bin\x64\Debug\net10.0-windows10.0.19041.0\AppxManifest.xml
```

发布版本目前未配置签名证书；正式分发前需要在本地或 CI 提供证书并启用 `AppxPackageSigningEnabled`。

## 项目结构

| 项目 | 说明 |
| --- | --- |
| `EliTool` | WinUI 3 主程序：窗口、导航壳、页面 / ViewModel、服务 |
| `EliTool.Core` | 与 UI 无关的纯逻辑：进制转换、Windows 体验注册表目录与状态判定、文件服务等 |
| `EliTool.BasePackage` | 导航 / 页面服务等基础契约 |
| `EliTool.Tests` | xUnit 纯逻辑测试：窗口尺寸策略、tweak 状态、内置目录路由与进制转换 |

## 说明

- Windows 体验整理只写入 `HKEY_CURRENT_USER`，不需要管理员权限；关闭会写入 0，恢复会写回 1（不会删除原值），部分设置需要重新登录或重启文件资源管理器后生效。
- 原先的插件体系已移除；新增工具的方式是在 `ControlInfos.json`、ViewModel 类型与 `App.xaml.cs` 的页面映射中注册（正在规划统一的内置工具注册表）。
- 第三方归属与许可证见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## License

MIT — 见 [LICENSE.txt](LICENSE.txt)。
