# EasyTool

> **这个项目可以直接当成一个「原型」继续往下做。** 外壳、数据存储、主题、托盘、单实例、发布链路都已跑通，六个内置工具也都实现了可用的最小闭环（不是空壳 demo）。想改成自己的工具箱，最省事的路径是：照着 `src\EasyTool.App\Apps\CoreApps.cs` 写一个 `IApp` 实现，再到 `AppRegistry.Create()` 里加一行，剩下的壳不用动。代码里没有隐藏依赖、没有服务端、没有账号体系，拿走去改成别的产品也成立。

一个 Windows 桌面小工具：主界面像手机桌面，一格一个工具，点开就是这个工具的完整界面。窗口固定 340×600、无边框自绘标题栏、所有数据放在程序目录 `data\` 里（绿色便携，删目录即走）。

技术栈：.NET 8 + WPF，发布成自包含单文件 exe，目标机不需要装 .NET 运行时。

![EasyTool 介绍图](设计/介绍图/EasyTool介绍图.png)

## 目录

- [内置工具](#内置工具)
- [快速开始](#快速开始)
- [构建与发布](#构建与发布)
- [项目结构](#项目结构)
- [几个设计取舍](#几个设计取舍)
- [已知限制](#已知限制)
- [文档](#文档)
- [许可](#许可)

## 内置工具

主页 4 列 × 3 行分页方格，超出自动翻页。内置六个应用，可在「应用管理」里随时启停：

| 工具 | 一句话 | 关键能力 |
| --- | --- | --- |
| 📋 剪切板 | 分组收文字与图片 | Ctrl+V / 列表右键 / 拖图片手动收；单击复制、双击改字；编辑态多选、拖动排序、批量删除与移组 |
| 🚀 快速启动 | 拖文件进来当快捷方式 | 方格按文件真实图标显示（shell 256px jumbo）；分组管理、按住拖动换位、右键移除 |
| 🖱️ 模拟点击 | 一个键点一个屏幕位置 | 点键 / 脚本 / 宏三页签；全局钩子不吞键；悬浮键帽平时点击穿透 |
| ✂️ 截图 | 框选屏幕任意区域 | 画面 1:1 不被压暗；双击截整屏、Esc 取消；自动复制；当天临时预览 3 条 |
| 🌐 翻译 | 中英互转 | 百度翻译 API；密钥 DPAPI 加密不落明文；译文自动复制 |
| 🧩 应用管理 | 启停内置应用 | 滑动开关，主页实时增减方格（自身不可关） |

<details>
<summary><b>展开看每个工具的细节</b></summary>

- **主页**
  56×56 圆角渐变方格 + 彩色 emoji 图标，底部胶囊圆点、左下角 ☰ 气泡进设置。可指定一个壁纸文件夹（换一张 / 清除 / 用示例壁纸），上盖一层白色蒙版；从托盘或最小化恢复时自动换一张。
- **剪切板**
  分组胶囊可新建 / 重命名 / 删除；单击复制、双击改字、`⋯` 菜单（复制 / 编辑 / 移到其它分组 / 删除）；编辑态支持多选、拖动排序、批量删除、批量移组；「清空」只作用于当前分组；条目上限默认 500。
- **快速启动**
  文件或文件夹拖进窗口即变方格；点方格打开目录 / 运行程序 / 用默认程序打开；分组胶囊切换与新建；按住方格拖动实时换位；底部「编辑」进勾选态做批量删除与「移到分组」，只勾一个时可改标题与路径。
- **模拟点击**
  **点键**：一个键绑一个屏幕坐标，`J`、`F1`、`Ctrl+3`、鼠标侧键 `X1/X2`、中键都能绑，全局生效且不吞键；触发时光标真的跳到目标点点击再归位，支持左右中键 / 双击 / 连点次数与间隔；急停键默认 `F12` 可改，带总开关。
  **模拟键**：每个启用中的点键在坐标中心浮一颗黑底半透明键帽（只写触发键），整体透明度 30%–100% 可调；平时完全点击穿透，只在「✎ 编辑」里可拖，拖动即改坐标。
  **点键分组**：切组后只有该组的点键挂热键、才显示模拟键；新建 / 重命名 / 删除分组（删组连键一起删）。
  **脚本**：多步（点击 / 等待 / 按键 / 循环 / 备注），步骤可上下移动、点行编辑，支持全局循环次数、轮间隔、坐标与间隔抖动，运行时当前步高亮。
  **宏**：`F9` 录制 / `F10` 结束（只记键鼠动作），列表可回放 / 重命名 / 复制 / 导出 `.macro` / 删除，回放支持 0.5–2× 速度、重复或无限次、回放时隐藏本窗口。
- **截图**
  全屏框选，选区不被压暗；先框、再调（四边四角可拉伸、内部可拖动）、后确认；结果存 `data\images\yyyyMM\*.png`，不进剪切板应用，默认自动复制到系统剪贴板；页内「最近截图」临时预览只留当天最近 3 条（过 0 点清空，每张至少留 3 小时），条数 / 天数 / 是否存档 / 是否自动复制都能改。
- **翻译**
  中英互转、方向一键切换；密钥用 DPAPI（CurrentUser）加密存进 `db.json`，界面「显示」只是把文字设透明，不落明文；译文自动复制。
- **设置**
  主题（白色 / 暗色）与独立的标题栏亮暗、启动页三种模式、壁纸、窗口置顶 / 尺寸 / 最小化与关闭行为、数据目录、条目上限。
- **外壳**
  ✕ 退出、— 收托盘、单实例、窗口大小与位置记忆。

</details>

## 快速开始

仓库里不含编译产物（`dist\` 已被 `.gitignore` 忽略），直接按下面的命令构建一次即可：

```powershell
# 需要 .NET SDK 8（global.json 已锁 8.0.403）
git clone https://github.com/smartgrass/XCEasyTool.git
cd XCEasyTool
dotnet publish .\src\EasyTool.App\EasyTool.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=false `
  -p:DebugType=none -o .\dist
.\dist\EasyTool.exe
```

发布后 `dist\EasyTool.exe` 约 147 MB，必须和同目录 5 个原生 DLL 一起运行（`wpfgfx_cor3.dll`、`PresentationNative_cor3.dll`、`D3DCompiler_47_cor3.dll`、`PenImc_cor3.dll`、`vcruntime140_cor3.dll`）。想要单包分发就直接压这 6 个文件，压缩后约 65 MB，**不要**把 `data\` 打进去（那是运行数据）。

首次运行在 exe 同级生成 `data\`：

```
data\
  db.json                 设置 + 分组 + 条目 + 快捷方式 + 点键/脚本/宏（先写 .tmp 再原子替换）
  images\yyyyMM\*.png     截图与收进来的图片
  wallpaper_cache.*       当前壁纸缓存
  logs\  webview\         日志与 WebView2 用户数据
```

调试时可直接跳页：

```powershell
EasyTool.exe --page=settings
EasyTool.exe --page=core.clipboard   # core.quick / core.clicker / core.screenshot / core.translate / core.apps
```

## 构建与发布

```powershell
# 只编译
dotnet build .\src\EasyTool.App\EasyTool.App.csproj -c Release

# 发布单文件（原生库外置 + 不压缩：启动最快，换版本不用往临时目录解压）
# 发布前先关掉正在运行的 EasyTool，否则 exe 被占用
dotnet publish .\src\EasyTool.App\EasyTool.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=false `
  -p:DebugType=none -o .\dist

# 分发 zip（只压 exe + 5 个原生 DLL，不含 data\）
cd .\dist
Compress-Archive -Path .\EasyTool.exe, .\wpfgfx_cor3.dll, .\PresentationNative_cor3.dll, `
  .\D3DCompiler_47_cor3.dll, .\PenImc_cor3.dll, .\vcruntime140_cor3.dll `
  -DestinationPath .\EasyTool-0.1.0-win-x64.zip -CompressionLevel Optimal -Force
```

发布形态实测（本机 win-x64，启动 = 进程起到窗口可见）：

| 形态 | 分发体积 | 启动 | 私有内存 | 备注 |
| --- | --- | --- | --- | --- |
| 单文件 + 压缩 + 原生库内嵌 | 68 MB / 1 个文件 | ~750 ms | 217 MB | 每次换版本首启往 `%TEMP%\.net\` 解压 |
| **单文件 + 不压缩 + 原生库外置（现用）** | 147 MB / 6 个文件 | ~485 ms | 145 MB | 无解压、无临时目录 |
| 自包含文件夹 | 160 MB / 464 个文件 | ~485 ms | 146 MB | 文件太多，不便拷 |
| 框架依赖单文件 | 0.2 MB / 1 个文件 | ~510 ms | 145 MB | 目标机需装 .NET 8 桌面运行时 |

WPF 用不了裁剪（`NETSDK1168`）和 Native AOT，所以体积下限就是「运行时 + WPF」。压缩只省分发体积却拖慢首启，因此关掉。

## 项目结构

```
src\EasyTool.App      WPF 外壳与全部界面
  Views\              主页 / 剪切板 / 快速启动 / 模拟点击 / 截图 / 翻译 / 设置 / 应用管理
  Services\           全局钩子、点击注入、脚本执行、宏回放、截图框选、悬浮键、主题、图标、DPAPI
  Apps\CoreApps.cs    六个内置应用的元数据与视图工厂（加自己的工具从这里开始）
  AppRegistry.cs      应用登记表（决定主页显示哪些方格）
  Themes\Styles.xaml  按钮 / 卡片 / 开关 / 滑块 / 菜单 / 滚动条样式
  Assets\icons\       界面图标资源（128×128 PNG，Resource 通配打包）
src\EasyTool.Core     数据模型与存储（无 UI 依赖，可单独复用）
设计\                 需求规格 + 实现说明 + 界面原型 + 介绍图
global.json           锁 .NET SDK 8.0.403
```

分层很薄：`EasyTool.Core` 只有模型和 JSON 存储，`EasyTool.App` 里每个工具是 `Views\XxxView.xaml(.cs)` 一个自包含页面，靠 `IAppContext` 拿服务和数据。想替换某个工具，删掉对应 View 与 `CoreApps.cs` 里的一行即可。

## 几个设计取舍

- **绿色便携**：数据全部在 `data\`，配置不写注册表；换机器拷走目录就能用，卸载就是删目录。
- **单文件发布但原生库外置**：`wpfgfx_cor3.dll` 等 WPF 原生库留在目录里，避免每次换版本首次启动解压到临时目录。
- **不做全局剪贴板监听**：剪切板只在 `Ctrl+V` / 右键 / 拖图时收，不轮询、不挂系统钩子，避免和别的剪贴板工具打架（模拟点击有自己的键鼠钩子，是该功能本体）。
- **截图用物理像素铺屏**：`SourceInitialized` 里 `SetWindowPos` 按物理像素铺满虚拟屏，绕过 WPF 的 DIP 换算，否则 150% 缩放下画面被放大、选区错位。
- **拖拽排序不靠 `Order` 排序**：拖动时就地重排数组，松手后按 `0..n-1` 重写 `Order`，否则会把刚拖好的顺序排回原样。
- **图标走 shell jumbo**：快速启动取文件自身真实图标（`SHGetFileInfo` + `SHGetImageList(256px)`），不是给每个类型配统一色块。

## 已知限制

- 剪切板不自动收内容，只能手动触发（设计如此）
- 收进来的图片按 1600px 宽重编码成 PNG，不保留原始分辨率
- 单实例：重复双击只唤起已运行窗口
- 「图片」应用暂时下线（`ImageApp` / `ImageView` 代码保留，`AppRegistry.Create()` 里取消注释一行即可接回）
- 主页图标排序固定，拖动排序待做
- 模拟点击的点键分组只影响触发键 / 模拟键 / 方格；脚本与宏在任何分组下都能跑
- 管理员权限的目标窗口里，普通权限的 EasyTool 注入点击会被 UIPI 拦掉（设置里有「以管理员身份重启」）
- 全屏独占的游戏里钩子可能收不到键
- 仅在 Windows 10/11 x64 上验证过，未做 ARM64 与高 DPI 多屏混合缩放的完整测试

## 文档

| 文件 | 内容 |
| --- | --- |
| `设计\需求规格说明.md` | 需求与界面规格：按模块组织，附录存需求演进 |
| `设计\实现说明.md` | 代码结构、关键实现选择（含踩坑）、数据约定、验收状态、下一步 |
| `设计\原型\界面原型_v8.html` | 全量界面原型，浏览器打开即可看交互 |
| `设计\原型\*.html` | 快速启动 / 模拟点击 / 点键分组 / 点键悬浮键 / 截图预览 的分期原型 |
| `设计\介绍图\EasyTool介绍图.png` | 对外介绍图，一张图列完六个应用 |

## 许可

[MIT](LICENSE) © 2026 smartgrass

拿去改、拿去商用都行，出问题自己负责——尤其「模拟点击」会真的移动光标并向系统注入键鼠事件，全屏独占游戏、反作弊环境、自动化测试场景请自行评估风险。
