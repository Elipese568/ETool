# ETool

Elipese Tool Gallery — 一个基于 WinUI 3 的 Windows 桌面小工具箱。所有工具都是随应用发布的内置能力，不加载外部插件。

## 内置工具

| 分类 | 工具 | 能力 |
| --- | --- | --- |
| 开发人员工具 | JSON → C# 实体类转换器 | 可配置命名、注释、命名空间等选项，从 JSON 生成 C# 实体类，支持读写文件 |
| 开发人员工具 | 进制转换器 | 2 / 8 / 10 / 16 进制互转，任意精度整数，结果可分别复制 |
| 开发人员工具 | 图片格式转换器 | 选择或粘贴图片，预览后转换为 PNG / JPEG / BMP / TIFF 并另存 |
| 开发人员工具 | 文本清理与统计 | 清理文本、去除 Markdown、统一标点，并统计词、字符、行数和 UTF-8 字节数 |
| 开发人员工具 | 行处理与命名转换 | 按行保序去重或 Ordinal 排序，转换 camelCase / PascalCase / snake_case / kebab-case / CONSTANT_CASE |
| 开发人员工具 | 编码与 JSON 格式化 | Base64 / URL 编解码、URL 提取、JSON 美化与压缩 |
| 开发人员工具 | 时间戳转换 | Unix 秒 / 毫秒与本地日期时间双向转换，显示 UTC 对照并提示 DST 歧义 |
| 开发人员工具 | 计算器与单位换算 | 递归下降科学计算器、进制与常用单位（存储 / 长度 / 重量 / 时间 / 温度）换算 |
| 开发人员工具 | 正则替换与模板 | 线性时间/防回溯正则替换，`{{text}}` 模板变量插值及常用包裹预设 |
| 开发人员工具 | 路径与文件哈希 | 提取路径/文件名，选择文件后流式计算 SHA-256 与 MD5（单文件 ≤ 256 MiB、最多 32 个） |
| 开发人员工具 | 简繁转换 | 使用 Windows LCMapStringEx 离线简繁互转，支持自动/简→繁/繁→简 |
| 开发人员工具 | 短语模板沙盒 | 手动展开 19 个日期/时间/UUID/剪贴板等宏，实时预览，不注册全局热键 |
| 图片与识别 | 取色与色值转换 | 从图片取色或解析 HEX/RGB/HSL，输出 HEX/RGB/RGBA/HEX_0x/HSL/HSV/CMYK/DEC 8 种格式 |
| 语言与翻译 | 多引擎翻译对照 | OpenAI 兼容接口与 Ollama 并排翻译，提示词预设（精准/学术/口语/代码/润色）、≤120 条术语表、取消/超时 |
| 语言与翻译 | 翻译记录与词典 | 本地翻译历史（可选保存）、生词本、CSV/Anki 导出、Free Dictionary API 英文词典（手动查询） |
| 效率工具 | 待办清单 | 本地清单/任务/到期/子步骤/标签；中英文自然语言快速添加，仅页面内到期提示，无后台提醒 |
| 效率工具 | 剪贴板工作台 | 手动读取当前剪贴板（文本/HTML/图片/文件列表），搜索、置顶、编辑文本、合并复制、删除；不监听剪贴板 |
| 效率工具 | 通用文件预览 | 只读预览文本/代码/Markdown、图片与 PDF；不做 Office/CAD/音视频等重型预览 |
| 系统工具 | 文件占用检测 | Restart Manager 只读查看占用文件的进程（PID/应用/路径/风险），不结束任何进程 |
| 图片与识别 | 图片转文字 | Windows 本地 OCR，图片选择/剪贴板粘贴、语言选择、行/段落结果与复制；简单表格按坐标重建并导出 Markdown / CSV（UTF-8 BOM、公式注入防护） |
| 图片与识别 | 图片标注 | 矩形/椭圆/线/箭头/画笔/文字/序号/高亮/马赛克/模糊/橡皮擦/裁剪，撤销重做 ≤50，Win2D 导出 PNG（不覆盖原图） |
| 图片与识别 | 拼图工作台 | 最多 9 张图，竖排/横排/网格布局、间距/内边距/圆角/背景、90°旋转、预览、PNG 导出与复制 |
| 图片与识别 | 图片查看器 | 同目录图片自然排序浏览、上一张/下一张、缩放/平移、适配/1:1、文件与尺寸信息 |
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
| `EliTool.Core` | 与 UI 无关的纯逻辑：进制转换、文本清理/编码/时间戳、计算与单位换算、Windows 体验注册表目录与状态判定、文件服务等 |
| `EliTool.BasePackage` | 导航 / 页面服务等基础契约 |
| `EliTool.Tests` | xUnit 纯逻辑测试：窗口尺寸策略、tweak 状态、内置目录路由、进制转换与第一批文本/计算工具 |

## 说明

- Windows 体验整理只写入 `HKEY_CURRENT_USER`，不需要管理员权限；关闭会写入 0，恢复会写回 1（不会删除原值），部分设置需要重新登录或重启文件资源管理器后生效。
- 原先的插件体系已移除；新增工具的方式是在 `ControlInfos.json`、ViewModel 类型与 `App.xaml.cs` 的页面映射中注册（正在规划统一的内置工具注册表）。
- 第三方归属与许可证见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## License

MIT — 见 [LICENSE.txt](LICENSE.txt)。
