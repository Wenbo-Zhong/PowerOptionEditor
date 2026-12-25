# Power Option Editor

查看并修改 Windows 电源方案设置，包括新版 Windows 隐藏的高级选项。界面支持简体中文、繁体中文和英文。许可：[GNU GPL v3](LICENSE)。

## 桌面与 AI 协作

「电源模式」页可编辑处理器、图形和 AMD Power Slider 的 Overlay 档位（0–3）。AMD 档位写入所选模式的用户覆盖项，再用 Windows 电源接口读回核对，可能需要管理员权限。下拉框选择要查看或修改的模式，不会切换系统模式。表格按插电、离电分别显示自定义值、模式预设或从活动基础计划继承的值。勾选「仅显示与基础计划不同的项」可比较数值，相同数值的自定义项也会被筛掉。

点「写入数值」只保存有变化的一侧或两侧。清除某一侧的覆盖会立即恢复该侧的模式预设，没有预设时继承基础计划。双击优先定位自定义值所在的注册表项，其次是模式预设，最后是设置定义。更换系统模式或电源计划后点「刷新」。

在搜索框输入名称、GUID 或 Windows 别名（如 PERFEPP、SMTUNPARKPOLICY）。选中设置后点「复制详情」，可以把方案、交流电和电池值、可用默认值、说明和枚举选项一起发给别人。部分处理器设置提供额外解释。别名来自本机 powercfg /aliases，缺失时仍可用 GUID。

解决方案同时生成独立的 PowerOptionEditor.Mcp.exe。两个程序共享设置目录、场景和 XML 代码，均面向 .NET Framework 4.0 完整版 x64。MCP 需要支持新版电源 API 的 Windows。只使用桌面功能时只需部署 PowerOptionEditor.exe。

### 连接 MCP

使用本地 stdio 客户端启动 PowerOptionEditor.Mcp.exe，无需打开桌面窗口。在项目根目录构建后，可用以下命令注册到 Codex。

~~~powershell
codex mcp add power-options -- (Resolve-Path .\bin\Release\PowerOptionEditor.Mcp.exe).Path
~~~

默认只读。可以直接问「请用 power-options 逐页检查全部日常设置，列出游戏场景对它们的覆盖，分别解释插电和离电的取舍」。

- get_power_snapshot 首次返回目标、场景、覆盖项和首批日常设置。把返回的 scheme 和 daily.nextOffset 作为 scheme、offset 继续查询，直到 nextOffset 为空。各页重新读取系统，调整电源方案后请重新开始。覆盖层可按各自的 scheme GUID 查询。
- get_power_setting 接受 setting 别名或 GUID。list_power_groups、list_power_settings、search_power_settings、list_profiles、get_profile_settings 用于定向查询。AC 表示插电，DC 表示电池，空值表示未读取到或未覆盖。
- get_system_info、list_power_schemes、compare_power_settings 和 analyze_power_policy 提供硬件概况、方案列表、与已知默认值的差异和策略提示。分析结果取自配置，实际影响需结合平台支持与测量判断。
- export_power_settings 返回 XML 文本。使用同一个 snapshot 和 nextOffset 逐段拼接 xml 字段。preview_power_import 接收完整 xml 文本。XML 备份包含方案和覆盖层的可读数值，场景与隐藏属性单独管理。

### 可选写入

只有将 --allow-write 作为服务程序的启动参数时才提供 apply_power_changes 和 preview_power_rollback。服务沿用启动账户权限。先调用 preview_power_changes，例如以下请求参数。

~~~json
{"changes":[{"setting":"PERFEPP","ac":35,"dc":50}]}
~~~

scheme 默认为活动方案，profile 可指定已有场景 GUID。hidden 控制全局隐藏属性，defaults 请求可用的方案默认值。单次最多 100 条。预览 XML 导入也走同一写入流程。核对差异后，在同一会话用最新预览的 token 调用 apply_power_changes。令牌限用一次，五分钟有效。令牌用于关联预览，由客户端负责征求用户确认。

服务写入前复核原值，在 %LOCALAPPDATA%\PowerOptionEditor\Backups 保存原值 JSON，写后读回。失败时尝试撤销已写入的值并报告失败项。preview_power_rollback 可预览撤销本会话最近一批成功修改。跨会话可将备份中的 changes 分批交给 preview_power_changes。场景覆盖下次进入场景时生效，桌面端点「刷新」查看改动。

构建后可用 PowerShell 7 运行 `pwsh -File scripts/test-mcp.ps1` 检查只读协议、分页、场景与 XML 往返。

## 参与翻译

界面文案集中在 [`locales/`](locales/)：`en.xml`、`zh-Hans.xml` 和 `zh-Hant.xml`。新增语言只需复制英文文件、翻译文本并提交对应语言的 XML，无需修改 C# 或工程文件。程序按系统界面语言选择翻译，缺失条目回退英文；语言文件自动嵌入 EXE。贡献步骤见 [Translation guide (English)](locales/README.md)，校验命令为 `python scripts/validate-locales.py`。

## 工程与开源编辑器

这是标准的传统 C# / MSBuild 4.0 工程，目标固定为 **.NET Framework 4.0 完整版、x64**，没有第三方运行依赖。

- SharpDevelop：打开 `PowerOptionEditor.sln`，选择 `Debug | x64` 或 `Release | x64` 后构建。此格式供支持传统 .NET Framework 工程的 IDE 使用。
- VSCodium：打开项目目录，执行默认构建任务（Ctrl+Shift+B）。代码补全需要自行配置支持传统 C# 工程的扩展，构建不依赖扩展。
- 命令行：运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1`。

构建机器需要 Windows、.NET Framework 的 MSBuild，以及 **4.0 引用程序集**（例如 Windows SDK 7.1 提供的目标程序集）。仅安装新版 .NET SDK 不等于安装了这些组件。现代构建机器也可以通过 NuGet 包 `Microsoft.NETFramework.ReferenceAssemblies.net40` 取得引用程序集，将包中 `build\.NETFramework\v4.0` 的绝对路径传给脚本：

```powershell
.\build.ps1 -Configuration Release -FrameworkPath 'D:\reference-assemblies\v4.0'
.\build.ps1 -Configuration Debug -FrameworkPath 'D:\reference-assemblies\v4.0'
```

也可直接构建：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe PowerOptionEditor.sln /t:Rebuild /p:Configuration=Release /p:Platform=x64
```

输出位于 `bin\Release\` 或 `bin\Debug\`。部署时只需复制 `PowerOptionEditor.exe`；PDB 仅用于调试，不需要额外的 `.exe.config` 文件。目标电脑仍需安装 .NET Framework 4.0 完整版或兼容的更新版本。构建脚本使用自身目录定位工程，可以从其他工作目录调用。

## 目录与源码导航

```text
PowerOptionEditor/
├── PowerOptionEditor.sln / PowerOptionEditor.csproj
├── build.ps1 / app.manifest
├── src/
│   ├── Program.cs
│   ├── UI/
│   ├── Power/
│   ├── Profiles/
│   └── Platform/
├── locales/
├── scripts/
└── docs/
    └── reviews/
```

- [`src/Program.cs`](src/Program.cs)：启动入口及 `/dump` 诊断。
- [`src/UI/`](src/UI/)：`MainForm.cs` 负责筛选和编辑操作，`MainForm.Catalog.cs` 负责后台目录读取、缓存与场景切换，`MainForm.Layout.cs` 负责控件初始化、布局与主题事件；`AppTheme.cs`、`Ui.cs` 提供主题控件与翻译加载。
- [`src/Power/`](src/Power/)：`PowerCatalog.cs` 提供电源读写入口，`PowerCatalog.Registry.cs` 补充注册表目录、默认值和不可用选项处理，`LegacyCatalog.cs` 保留 Server 2003 接口；`PowerModels.cs` 定义方案与设置数据，`PlanFile.cs` 处理 XML 导入、导出。
- [`src/Profiles/`](src/Profiles/)：`ProfileDefinitions.cs` 定义已知场景的 GUID、翻译键和默认优先级，`ProfileCatalog.cs` 读取本机场景目录及覆盖值。本机 `Profile\Events` 的优先级优先于默认定义。
- [`src/Platform/`](src/Platform/)：`Dpi.cs` 处理 DPI 适配，`NativeMethods.cs` 集中 Windows 接口声明及原生结构布局。
- [`locales/`](locales/)：界面与场景翻译；[`scripts/`](scripts/)：校验工具；[`docs/reviews/`](docs/reviews/)：历史提交的评审记录。

新增 C# 文件时，需要在根目录的 `PowerOptionEditor.csproj` 中加入相应的 `Compile` 条目。翻译校验递归扫描 `src/` 下的所有 C# 文件。

## 最低运行环境

**Windows Server 2003 SP2 x64，安装 .NET Framework 4.0 完整版（包含 x64 CLR）**。不包括未安装 SP2 的 Server 2003。微软的 [.NET Framework 4 系统要求](https://www.microsoft.com/en-us/download/details.aspx?id=17851)列出了 Server 2003 SP2。

请保持目标版本为 4.0；不要升级为 4.5 或更新版，也不要改成现代 .NET。工程对框架版本与 x64 目标做了构建检查。当前工程转换保留原有程序行为：

- Server 2003 使用 `EnumPwrSchemes / ReadPwrScheme / WritePwrScheme` 等旧式电源接口。
- Vista 及更新系统探测并使用新版电源接口；Server 2003 没有新版隐藏属性和 XML 电源方案导入、导出功能。
- 新版 DPI API 缺失时已有回退处理。

编译成功不能替代真实旧系统验证。发布前应在 Server 2003 SP2 x64 虚拟机安装 .NET 4.0，检查启动、枚举电源方案、读取和写入旧式设置；先记录原值，验证后恢复。本工程改造未在真实 Server 2003 上执行运行验收。

## 用法

支持深色模式的 Windows 会按系统的应用颜色模式显示界面，运行中切换深浅模式也会自动更新；高对比度模式优先采用系统配色。旧系统保持原有系统配色。

切换标签页会复用已加载的日常设置及场景目录，并恢复列表选中项和滚动位置；场景覆盖数值仍会在切换时读取。若通过其它工具修改了电源设置，点击「刷新」重新读取。窗口最小化恢复后会重新校正布局。

选择电源方案，查看分组设置，修改交流电、电池数值后点「写入数值」。新版系统可以修改隐藏属性，双击项目打开注册表，并导入、导出兼容 Power Settings Explorer 的 XML。写入被拒绝时可以使用「以管理员重启」。

日常页的「取消隐藏所有隐藏选项」会处理完整设置列表，不受搜索条件限制，仅清除隐藏标志，保留其它属性和电源数值，并报告成功与失败数量。场景菜单仅显示至少存在一个交流电或电池覆盖值的场景；空键不算可调整目标。

「场景」页支持处理器电源管理的低延迟、持续性能、游戏、低功耗、待机、关屏、受限、高耗电、实用程序、效率模式、多媒体、入门性能和后台场景。场景按本机 `Profile\Events` 的优先级降序排列，并隐藏没有可调整覆盖值的场景。日常、场景选项卡包含各自的工具栏、设置列表和编辑区。场景页仅显示场景菜单，自动汇总该场景实际存在的方案及滑块覆盖层；多个来源在列表分组中标注，保存仍写回原方案。

场景值直接读取 `PowerSettings\<处理器子组>\<设置>\<场景>\<方案>` 下的 `ProvAcSettingIndex` / `ProvDcSettingIndex`，不使用日常值代替。交流电和电池均无覆盖值的设置不显示；仅一侧缺失时，该侧显示「未覆盖」且不可编辑。查看和保存均不会创建缺失的键或字段。频率上限为 0 时显示「不封顶」。场景保存只写现有的这两个 DWORD 字段，不切换或重新激活电源方案，下次进入该场景时生效。场景页不提供日常方案的默认值恢复、隐藏属性修改及 XML 导入导出；旧式系统禁用场景页。

只读诊断（不修改电源设置）：

```powershell
.\bin\Release\PowerOptionEditor.exe /dump D:\power-settings-dump.txt
```
