# STAY-opencore tool

> 基于 `ic005k/OCAuxiliaryTools`（Qt5/6 + C++，约 3.7 万行）重构的 WinUI 3 (C#) OpenCore 配置工具，属 STAY 黑苹果工具系列。
> 把 OpenCore `config.plist` 配置城堡从 Qt/C++ 的旧城墙，迁到 Fluent Design 的新地基。

## 技术栈

- .NET 8 / Windows App SDK 2.2（unpackaged，`WindowsPackageType=None`；从 1.6 升级，规避 1.6 的 SxS manifest 冲突 bug）
- WinUI 3 + 侧栏导航（248px 固定侧栏 + ListView，仿 STAY 家族）+ Mica Alt 云母背景
- MVVM 分层：Models / ViewModels / Views / Services / Helpers
- plist 读写基于 `System.Xml.Linq`，完整支持 dict / array / string / integer / true / false / data / date / real

## 目录结构

```
src/OCAT.WinUI/
  App.xaml(.cs)          应用入口、窗口尺寸（代码内设置，规避沙箱 XAML 编译器 bug）
  MainWindow.xaml(.cs)   NavigationView 主外壳、文件对话框、页面路由
  Models/                ObservableObject、PlistNode 递归数据模型
  Services/              Plist / Esp / OcValidate / Database / GitHub / Kext / Identity / Toolkit / Search / FilePicker / UndoRedo / Snapshot / Diff / SettingsStore
  ViewModels/            Main + 各功能页 ViewModel（含 GuardViewModels：快照/对比）、RelayCommand
  Views/                 Home / Section / Validate / Snapshot / Diff / Database / Preset / Sync / KextDownload / Toolbox / Esp / Settings / About
  Helpers/               OpenCoreCatalog（8 大分区元数据、字段字典）
  SampleData/            真实 OpenCore config.plist 样本
  Assets/                应用图标、kext_catalog.json（96 项 Kext 目录，家族共享）
  ui-preview.html        可交互的界面预览（无需编译即可查看全部页面）
```

## 已实现功能

1. **plist 核心引擎**：递归模型吞下 Apple plist 全部数据类型并保留注释，数据驱动、自适应新键（对齐原项目的"自适应"特性）。
2. **8 大分区原版式表格编辑器**（已按原版重构）：ACPI / Booter / Kernel / Misc / NVRAM / PlatformInfo / UEFI / Root。
   - 每个分区按子标签分页：**Add / Delete / Patch / Quirks / ...**（对应原版 `listSub`）
   - **数组类子节**（如 Kernel.Add、Kernel.Patch、UEFI.Drivers）→ 表格行内编辑：列由 plist 数据自动推导（`BundlePath / Comment / Enabled / MinKernel / MaxKernel` 等，遵循原版列排序规则），带 + 添加 / 删除 / ↑ / ↓ 排序按钮
   - **字典类子节**（如 Quirks、Boot、Security、Generic）→ 键值表单：布尔项复选框、标量文本框
   - 编辑直接写回 plist 节点树，自动标记 dirty
   - 早期版本为通用 plist 树浏览器，因与原版编辑范式不符已整体重写；保留侧栏导航，只改编辑区。
3. **文档管理**：打开 / 保存 plist，WinRT 文件选择器，状态栏。
4. **ESP 挂载重写**（本次新增）：纯 C# 重写原项目依赖外部 `FindESP.exe` / `diskutil` 的逻辑。
   - WMI 枚举卷，识别含 `\EFI` 目录的 FAT32 卷（即 ESP）
   - `mountvol.exe` 分配盘符挂载，支持卸载
   - 挂载后一键打开 EFI 目录或 `EFI\OC\config.plist`
   - 检测管理员权限并提示
   - 入口：导航栏底部「挂载 ESP」
5. **Fluent 界面**：NavigationView、Mica 背景、InfoBar 提示、主页分区卡片。
6. **OC 配置校验**（原 dlgOCValidate 重写）：内建启发式校验（Kext 重复/依赖缺失/Quirks 冲突/序列号异常等），可选调用外部 ocvalidate。
7. **配置数据库 + 一键生成 EFI**（原 dlgdatabase）：内置 43 份 Intel/AMD 基础配置，生成 EFI 目录结构、EFI 备份、保存即迁移补齐缺失键。
8. **预设方案**（原 dlgPreset + Quirks 建议）：Intel 桌面/笔记本、AMD Ryzen、HDA 音频路由等预设，一键写入 Quirks。
9. **同步更新**（原 syncocdialog）：走 releases.atom 网页抓取检查 OpenCore 最新版本（无 Token、不受 API 限流），国内镜像 + 断点续传加速；支持本地全量包导入。
10. **在线下载 Kext 注入 EFI**（全新）：从 GitHub 官方仓库下载最新 Kext（Lilu 1.7.2 / WhateverGreen 1.7.1 / AppleALC 1.9.8 等实测地址），自动解压提取 .kext → 注入 EFI/OC/Kexts → 写入 Kernel.Add（读取 Info.plist 的 CFBundleExecutable）。内置 96 项 Kext 目录（家族项目 STAY-hackintosh 共享）。版本查询限流并行（8 路、带进度显示，不再串行等待半小时）；版本与资产链接均走 releases.atom + expanded_assets 网页抓取（无 Token、不受 GitHub API 60 次/小时限流，API 仅作失败兜底）；含多个独立 .kext 的包（如 VirtualSMC 插件）会全部注入，嵌套在 Contents/PlugIns 里的插件随父级复制、不重复写入 Kernel.Add；临时解压目录自动清理。网络加速服务的快/坏节点状态已加锁，8 路并行查询无竞态；设置页改代理会即时重建 HTTP 客户端生效。
11. **工具箱**：ASCII↔HEX 转换、DisplayLevel/ScanPolicy 位标志编辑、新增键字段、序列号/MLB/UUID/ROM 生成、FileVault 密码哈希、全局搜索。
12. **完整设置页**：主题切换、GitHub 镜像/HTTP 代理、Kext 仓库 URL、ocvalidate 路径、自动备份/自动校验开关，JSON 持久化。设置统一存于 `%LOCALAPPDATA%\STAY-OC\stay.settings.json`（不随单文件解包目录变化，重启/重打包不丢；各模块字段合并写入、互不覆盖，首次运行自动迁移旧位置设置）。
13. **14 套主题系统**（借鉴 STAY-hackintosh 家族主题）：跟随系统 / 浅色 / 深色 / 晨雾蓝 / 樱色 / 抹茶绿 / 奶油黄 / 薄荷青 / 紫罗兰 / 珊瑚橙 / 深海蓝 / 星云紫 / 松林绿 / 石墨灰。只切换明暗与强调色画刷，不覆盖原生控件模板，保持 Fluent 原生质感；选择自动持久化，下次启动自动套用。

### 配置安全网（新功能，14~17）

14. **撤销 / 重做**：文档级快照栈，命令栏按钮或 `Ctrl+Z` / `Ctrl+Y` 快捷键。智能合并连续输入（2 秒内算一次编辑、栈深上限 30），恢复时保持 Root 引用并通知编辑页重绑，不会让表格失效。
15. **配置快照时间线**：每次保存自动留带时间戳的 plist 快照，按配置名存于 `%LOCALAPPDATA%\STAY-OC\snapshots\`（最多 20 份、自动轮转）。侧栏「快照时间线」页可一键回滚、载入对比、删除、打开目录——比原版单个 `oldConfig.plist` 可靠得多。
16. **配置对比 Diff**：递归对比两份 plist 的键级差异（字典按键、数组按索引），标注新增/删除/修改及路径，可导出 Markdown 报告。侧栏「配置对比」页，基准 A 默认当前配置，也可从快照页直接载入历史版本对比。升级 OpenCore 时一眼看清谁动了什么。
17. **校验报告导出**：「OC 校验」页校验后可一键导出 Markdown 报告（配置名、时间、统计、逐条问题），论坛求助直接贴。
    - **Mica Alt 云母背景**（`MicaBackdrop { Kind = BaseAlt }`，老系统回落普通 Mica）：底层装饰层半透明，透出桌面壁纸色调 + 两团主题色光晕，与 STAY 家族一脉相承
    - **标题栏明暗同步**：DWM `DwmwaUseImmersiveDarkMode` 跟随主题，修复"选浅色主题、标题栏/系统区仍黑"的问题

> 家族关系：STAY-hackintosh（同系列兄弟项目，非同类）共享 96 项 Kext 目录、14 套主题体系与国内镜像实践；本项目不依赖、不修改 STAY 项目。

## 编译与运行

工程已编译通过并产出可运行 exe。两种发布形态：

| 形态 | 产物 | 体积 | 说明 |
|---|---|---|---|
| **单文件版**（推荐分发） | `release/single-file/STAY-opencore-tool.exe` | 约 88 MB | 内置 .NET 8 + WinAppSDK 2.2 运行时，拷到任意 Win10 1809+ x64 机器双击即用，目标机无需预装任何东西。首次启动解包到 `%TEMP%`，示例配置与 Kext 目录随包解包（已实测从临时目录加载）。自定义 `Program.Main` + `app.manifest` 支持单文件自包含启动。 |
| **文件夹版**（启动快） | `release/STAY-opencore-tool.zip` | 11 MB | exe + 依赖 DLL 需整包解压，首启约 0.15 秒。 |

单文件版由 `publish_single.py` 驱动 VS2022 MSBuild 发布（带 win-x64 RID 还原 + 自包含 + 单文件压缩）。核心配置已固化在 `OCAT.WinUI.csproj`：

```xml
<PublishSingleFile>true</PublishSingleFile>
<SelfContained>true</SelfContained>
<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>
<IncludeAllContentForSelfExtract>true</IncludeAllContentForSelfExtract>
<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
<PublishReadyToRun>false</PublishReadyToRun>
<DebugType>none</DebugType>
<SatelliteResourceLanguages>zh-Hans</SatelliteResourceLanguages>
```

> 瘦身借鉴 STAY 家族成熟方案：开压缩、砍 AI/ML/WebView2/Widgets 运行时资产、只保留中文语言资源——体积从 163 MB 降到 62.7 MB。

手动命令行（需 VS2022 C# 桌面工作负载 + .NET 8 SDK）：

```bash
# 文件夹版
dotnet publish src/OCAT.WinUI -c Release -p:Platform=x64 -o out/

# 单文件版
dotnet publish src/OCAT.WinUI -c Release -r win-x64 -p:Platform=x64 \
  -p:PublishSingleFile=true -p:SelfContained=true \
  -p:WindowsAppSDKSelfContained=true -p:EnableCompressionInSingleFile=true -o out/
```

## 单文件发布的两个关键坑（已解决）

1. **XAML 语法错误**：`App.xaml` 里内联的 `<ResourceDictionary>` 缺 `x:Key`，WinUI 3 不允许裸放——摊平到主字典即可。dotnet SDK 的残缺工具链把它掩盖成"神秘退出码 1 / targets(760,9)"，VS2022 完整 MSBuild 一编译就精确定位到 `WMC0060`。（同理，`Window Width/Height`、`Spacing` 属性也无故触发旧工具链崩溃，已移除。）

2. **单文件 SxS 启动失败（WinError 14001）**：单文件自包含 WinUI 3 需要三件套——自定义 `Program.Main`（调用 `WinRT.ComWrappersSupport.InitializeComWrappers()` + `Application.Start`）、`app.manifest`（供 SDK 注入 reg-free SxS 重定向）、csproj 的 `DISABLE_XAML_GENERATED_MAIN`。均已配齐。注意 `Program.Main` 里**不要**手动设 `MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY`，SDK 的 `[ModuleInitializer]` 会自动注入，手动设会覆盖它。

> 两个形态均已冒烟测试：exe 启动后窗口持续运行、无崩溃。环境要求 Windows 10 1809+ / Windows 11 x64。

## 移植范围

本次为**全功能移植**：plist 引擎、8 大分区编辑器、ESP 挂载重写、OC 校验、配置数据库与 EFI 生成、预设方案、同步更新、在线下载 Kext 注入 EFI、工具箱、14 套主题设置页，均已实现。原项目 3.7 万行中与 Windows 平台无关或已被现代方案替代的模块（如 FindESP.exe/diskutil 外部依赖、Qt 专属对话框）已用原生 C# 重写或合并。

若需进一步贴近原版，可继续移植：外部修改自动重载提示、目录实时同步、撤销/重做栈、SMBIOS/Clover 互导、OC 版本矩阵、启动自动检查更新。
