# ClosePip

ClosePip 是一个 Windows 托盘小工具：按下全局快捷键，关闭浏览器当前最上层的画中画窗口。默认快捷键是 `Esc`。

## 使用

1. 运行 `dist\ClosePip.exe`（Windows 10/11 x64，不需要另装 .NET）。
2. 首次启动会打开设置窗口。点击“录制快捷键”后按下新的组合键；修改立即生效并自动保存。点击“恢复默认快捷键”会回到 `Esc`。
3. 点窗口的关闭按钮（或按 `Alt+F4`）只是隐藏到系统托盘，程序继续工作。左键单击托盘图标重新打开设置；右键菜单包含“立即关闭画中画”“启用快捷键”和“退出”。
4. 只有托盘菜单的“退出”或设置窗口里的“退出程序”才会真正结束程序。

当画中画存在时，无论当前前台是浏览器、编辑器还是桌面，按快捷键都会关闭它。没有画中画时按键照常传给前台程序，所以默认的 `Esc` 不会平时被抢占。同时有多个画中画时，每按一次关闭最上层的一个。

## 支持的画中画

- 已实机验证：Microsoft Edge 159 的原生视频画中画，以及斗鱼网页通过 Document Picture-in-Picture API 创建的独立小窗。
- 原生视频画中画按浏览器提供的本地化标题识别，规则覆盖 Edge、Chrome、Brave、Vivaldi、Opera 等 Chromium 系浏览器，以及 Firefox。
- 文档画中画（网站自绘画中画内容，例如斗鱼）的标题通常是直播间标题，不是“画中画”。这类窗口只对 Chromium 系浏览器启用：先检查置顶窗口和画中画边框，再通过 Windows UI Automation 确认浏览器自带的关闭、返回标签页等框架控件；不依赖网页标题或页面内容。
- 只处理浏览器创建的独立顶层画中画窗口；网页内嵌播放器、浏览器自带迷你播放器、其它软件自己的悬浮播放窗口不在范围内。
- 标题表来自 Chromium 和 Firefox 官方本地化资源，覆盖常见界面语言。遇到未收录的标题时程序不会猜测；文档画中画缺少完整的浏览器框架证据时也不会识别，只会不响应。

Firefox 以及 Chrome/Brave/Vivaldi/Opera 与 Edge 共用相同或相近的窗口规则，但本次只在 Edge 上做了实机验证；其它浏览器未逐一实机验证。Firefox 的文档画中画不在当前支持范围内。

## 设置文件

设置保存在 `%LOCALAPPDATA%\ClosePip\settings.json`，与 exe 所在目录无关：

```json
{
  "version": 1,
  "enabled": true,
  "hotkey": { "key": "Escape", "modifiers": [] }
}
```

主键名使用 `Escape`、`A`–`Z`、`0`–`9`、`F1`–`F24`、方向键等；修饰键为 `ctrl`、`alt`、`shift`、`win`。文件缺失时使用默认值；文件损坏、版本不认识或按键无效时会把它改名备份为 `settings.json.bad`，然后恢复默认 `Esc`。设置目录不可写时，本次运行仍会应用快捷键并给出提示。

## 已知限制

- “任何地方”指当前交互桌面上的普通应用窗口，不包含锁屏和 UAC 安全桌面。
- 程序以普通权限运行。若浏览器以管理员身份运行，Windows 的完整性隔离可能拒绝关闭消息；此时需要以相同权限运行 ClosePip。程序不会自动提权，也不会强制结束浏览器进程。
- 关闭请求使用标准 `WM_CLOSE`；浏览器无响应或关闭失败时会托盘提示，下次按键可重试。
- 文档画中画依靠 Chromium 的窗口框架和辅助功能控件类名确认。浏览器改掉这些内部名称后识别会失效，此时程序宁可保持不响应，也不会退化为按标题或按任意置顶窗口关闭。
- 不写入开机启动项，不安装服务或浏览器扩展，不修改浏览器设置。需要开机运行时，可把 exe 的快捷方式放进启动文件夹。
- 单文件 exe 使用 .NET 自包含发布；首次运行时 .NET 可能把原生组件解包到临时目录，这是单文件运行时的正常行为。
- 应用运行时完全离线，不访问网络，也不读取代理设置。

## 构建

需要 .NET SDK（使用 11.0.101 构建，目标框架 `net10.0-windows`）和 Windows x64：

```powershell
.\build.ps1
```

脚本会运行单元测试，发布自包含单文件，并确认 `dist` 目录里只有 `ClosePip.exe`。构建依赖默认直连；如果依赖恢复失败，脚本只会为当次 `dotnet restore` 临时设置 `HTTP_PROXY`/`HTTPS_PROXY` 为 `http://localhost:7890` 后重试一次（可用 `-ProxyUrl ''` 禁用），不会修改系统或用户代理设置。`-SkipTests` 可跳过测试。

手动运行测试：

```powershell
dotnet run --project tests\ClosePip.Tests\ClosePip.Tests.csproj -c Release
```

测试覆盖快捷键解析/匹配、标题归一化、视频与文档画中画分类、UI Automation 失败回退、配置读写与损坏回退，共 19 项。

## 工程结构

- `src/ClosePip/Core`：快捷键模型、键盘钩子、PiP 识别与关闭、后台窗口扫描、配置存储。
- `src/ClosePip/UI`：托盘生命周期、设置窗口、隐藏消息窗口。
- `src/ClosePip/Interop`：Win32 P/Invoke 声明和原生 UI Automation 调用。
- `tools/generate_pip_titles.py`：从官方本地化资源刷新标题表；生成结果已提交，正常构建不需要联网。
- `tools/generate_icon.py`：生成多尺寸应用图标。
- `tests/ClosePip.Tests`：无第三方测试框架依赖的控制台测试。

运行时不注入浏览器、不安装扩展，只通过窗口消息关闭匹配到的画中画窗口。
