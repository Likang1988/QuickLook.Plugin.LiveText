# QuickLook.Plugin.LiveText

给 [QuickLook](https://github.com/QL-Win/QuickLook) 的第三方 **Live Text（实况文本）** 插件：图片和 PDF 预览**打开即可选字复制**，画面零变化。

**[中文](README.md) | [English](README_EN.md)**

![在 QuickLook 预览里直接拖选图片上的文字，右键菜单复制](image/demo.png)

*预览即选中：拖选文字 → 右键「复制文本」（或 `Ctrl+C`）→ 自动按段落/表格排版。*

## 它解决什么问题

预览图片、PDF 时，屏上的文字往往只能看不能拿。装上本插件后，图片/PDF 里的文字可以像网页正文一样拖选、`Ctrl+C`——体验对齐 Windows 11 照片「扫描文本」、微信图片提取文字、macOS Live Text：

- **图片**：默认用 OneOCR（Windows 11 截图工具同款引擎，零下载、不联网）识别，不可用时自动回退 WinOCR（Windows.Media.Ocr）
- **PDF**：全部接管——有文本层（text layer）的直接用 pdfium 读文本（精确、无识别误差），扫描页逐页走 OCR
- 通过 `IViewer.Priority = int.MaxValue` 压过内置 `ImageViewer` / `PDFViewer`；两个原插件保留，作为本插件加载失败时的兜底

## 环境要求

- Windows 10/11 **x64** + QuickLook **4.5**
- **为什么必须 x64**：随包发布的两个原生依赖都只有 x64 版本——pdfium（PDF 渲染与文本层）和 OneOCR（系统截图工具的组件，仅 x64）；打包脚本会显式剔除 x86/arm64 原生库。宿主在 64 位 Windows 上以 x64 进程运行，插件本体保持 AnyCPU 即可。
- OneOCR 组件来自系统应用「截图工具（ScreenSketch）」，由插件自动复制（见下文），缺它时自动改用 WinOCR，选字功能不受影响。

## 安装

### 方式一：.qlplugin 空格预览安装（推荐）

1. 到 Releases 下载 **`QuickLook.Plugin.LiveText-<版本>.qlplugin`**（当前 v1.0.2；约 25 MB / 122 文件）：
   - GitHub：<https://github.com/Likang1988/QuickLook.Plugin.LiveText/releases>
   - Gitea（内网）：<http://192.168.31.2:30000/likang/QuickLook.Plugin.LiveText/releases>
2. 在资源管理器里**选中**该文件，按 **空格** 用 QuickLook 预览 → 面板上点 **Install**；
3. **完全退出 QuickLook（托盘图标右键退出）再启动**，插件即生效。

安装落点为宿主「用户插件目录」，按宿主布局自动区分：

| 宿主布局 | 安装路径 |
|---|---|
| 便携版 | `<QuickLook目录>\UserData\QuickLook.Plugin\QuickLook.Plugin.LiveText\` |
| 商店版 / 新版 cargo 安装 | `%APPDATA%\pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.LiveText\` |
| 旧版非便携安装 | `%LOCALAPPDATA%\QuickLook\QuickLook.Plugin\QuickLook.Plugin.LiveText\` |

### 方式二：源码构建部署

克隆仓库后执行（详见[开发附录](#开发附录)「构建命令」），或一行到位：`./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart`。

### 临时停用（无需卸载）

```powershell
./scripts/plugin-toggle.ps1 -Name LiveText -Disable -Restart   # 停用并重启宿主
./scripts/plugin-toggle.ps1 -Status                            # 查看各插件启用状态
./scripts/plugin-toggle.ps1 -Name LiveText -Enable             # 恢复
```

原理：把 `QuickLook.Plugin.LiveText.dll` 改名为 `.dll.off`，不再匹配宿主扫描模式 `QuickLook.Plugin.*.dll`。脚本默认操作 `D:\PortableApps\QuickLook`，装在别处用 `-QuickLookDir <路径>` 指定；不带 `-Restart` 时记得托盘完全退出再启动。

## 怎么用

### 图片

1. 选中图片按空格预览，显示后**自动开始识别**（`LiveTextAuto` 默认开，无需点任何按钮）；
2. 左上角浅底徽标显示「正在识别…」→「识别到 N 处 · 引擎 · 耗时」，几秒后自动淡出，悬停左上角可重现；识别完成前可先选字，结果出来框即出现；
3. **在文字上拖拽=按字符选，在空白处拖拽=平移图片**；双击选词、三击选整行；
4. `Ctrl+A` 全选、`Ctrl+C` 复制（徽标提示「已复制 N 个字符」）、`Esc` 取消选择；右键菜单：复制文本 / 全选 / 取消选择 / 关闭文字识别（低频开关放最下方）；
5. 缩放、平移后识别框与选区自动重映射，选区不丢；工具栏默认隐藏，鼠标移过去才淡入。

### PDF

- **翻页**：滚轮、`PageUp`/`PageDown`、`←`/`→`、`Home`/`End`；
- **左侧缩略图栏**（thumbnail rail）：点击跳页；**单页 PDF 自动隐藏缩略图栏**，把宽度全让给正文；
- **缩放**：`Ctrl+滚轮` 或 `+`/`-`；打开时整页适配（contain）铺满正文区；
- 悬停右上角浮现工具栏：逆时针/顺时针旋转、**复制当前页为图片**（2 倍分辨率、不含界面元素）、**当前页另存为 PNG**；
- 左上角徽标：「第 N/M 页 · 文本层/OneOCR/WinOCR · 区域数」（与图片预览共用同款：浅底深字、自动淡出、悬停重现）；
- 文本层 PDF 用 pdfium `FPDFText_GetCharBox` 直接读字符框，精确到字；扫描页按 144 DPI 渲染后走 OCR。

### 复制即排版

- **表格转 TSV**：选区是多行多列时自动按列排成 TSV（列间 `\t`、行间换行），粘到 Excel / WPS 直接落格；表格上方的单格标题行保留、缺格补空；双栏正文不会被误判成表格；
- **段落重排**（paragraph reflow）：把 OCR/PDF 的视觉行重新并回真实段落（依据段间距、句末标点、首行缩进、序号项目符号），粘进 Word 不用手工调行；
- 复制入口（`Ctrl+C` / 右键「复制文本」）自动判定该用表格还是段落，无需选择。

### 识别质量（同机同图实测，每页 12 行真值）

| 样张 | Windows OCR（旧） | **OneOCR（默认）** | PaddleOCR（实验） |
|---|---|---|---|
| 1920×1080 中文 | 7/12 | **12/12** | 12/12 |
| 800×450（9px 小字） | 0/12 | 9/12 | 11/12 |
| 暗底终端 | 8/12 | **12/12** | 12/12 |
| 4000px 长图 | 11/12 | **12/12** | 12/12 |
| 中英混排 | 10/12 | **12/12** | 12/12 |
| 合计 | 36/60 | **57/60** | 59/60 |
| 单图耗时 | 0.1–0.4s | **0.17–0.38s** | 0.6–2.3s |

OneOCR 与 Windows 11 照片「扫描文本」同源（`oneocr.dll` + `oneocr.onemodel` + `onnxruntime.dll`），首次使用时从截图工具包复制到 `%LOCALAPPDATA%\QuickLook\LiveText\oneocr`（约 110MB，不联网，删了会自愈）。
调研见 [docs/live-text-research.md](docs/live-text-research.md)，基准见 [docs/ocr-bench-results.md](docs/ocr-bench-results.md)。

## 界面语言

- **跟随系统 UI 语言**：中文系统显示中文，其它语言显示英文（与宿主 QuickLook 同一判定口径 `CultureInfo.CurrentUICulture`）。
- 强制指定：设置环境变量 `QUICKLOOK_LIVETEXT_LANG=zh` 或 `en` 后重启 QuickLook。
- **界面语言 ≠ OCR 识别语言**：按钮菜单是什么语言，不影响识别出什么文字。识别语言由配置键 `LiveTextOcrLanguages` 控制（默认 `auto`，按内容自动识别），见下节。

## 配置项

所有键位于命名空间 `QuickLook.Plugin.ImageViewer.LiveText`（QuickLook 宿主设置存储），按需手动编辑：

| 键 | 默认 | 说明 |
|---|---|---|
| `LiveTextAuto` | `true` | 打开即自动识别 |
| `LiveTextOcrEngine` | `oneocr` | `oneocr` 或 `winocr` |
| `LiveTextOcrQuality` | `1` | 0=Fast / 1=Balanced / 2=Best |
| `LiveTextOcrLanguages` | `auto` | **OCR 识别语言**：`auto`，或逗号分隔的优先级（如 `zh-Hans,en`） |
| `LiveTextOcrMultilingual` | `true` | auto 策略下 CJK 与拉丁识别器投票合并（中英混排） |
| `LiveTextMinConfidence` | `0.45` | 行置信度阈值（confidence threshold；OneOCR 按词均值） |
| `LiveTextMaxImageSize` | `2600` | 送识别前长边上限（像素） |
| `LiveTextEnableCache` | `true` | OCR 结果缓存（LRU 5） |
| `LiveTextDim` | `false` | 识别后压暗背景（默认保持画面零变化） |
| `LiveTextOcrMultiPass` | `true` | 多路预处理取并集（灰度主路 + 二值化 + 反色），召回小字与低对比 |
| `LiveTextOcrBinarize` | `false` | OTSU 二值化，扫描件与严重低对比时再开 |
| `LiveTextOcrContrast` | `true` | 对比度拉伸预处理 |
| `LiveTextOcrAutoInvert` | `true` | 暗底图自动反色预处理 |
| `LiveTextOcrTiling` | `true` | 大图分块识别 |
| `LiveTextMinTextHeight` | `24` | 目标字高（像素），低于它允许放大后重识别 |

## 常见问题（FAQ）

**Q：预览闪退，或直接退化成文件信息页？**
最常见原因是插件扫描根里出现了**同名程序集副本**：`QuickLook.Plugin.LiveText.bak-*` / `QuickLook.Plugin.ImageViewer.bak-*` 备份目录残留、或插件目录里嵌套了 `QuickLook.Plugin` 子树——同名程序集多路径加载会让 WPF 报资源错误。把所有 `.bak-*` 挪到扫描根之外（推荐 `QuickLook\_plugin-backups\`，`pack-plugin.ps1` 会自动迁移）。PDF 报「pdfium 打不开」则检查 `pdfium.dll` 是否随插件部署。

**Q：装了却看不到选字功能？**
依次检查：① 是否被 `plugin-toggle` 停用、残留 `.dll.off`（`-Status` 查看，`-Enable` 恢复）；② 旧版 `QuickLook.Plugin.ImageViewer` 目录是否残留——同一程序集两份副本会互相冲突，只保留一份；③ 是否只关了预览窗口——换文件/改名后必须**托盘完全退出 QuickLook 再启动**；④ 悬停左上角看徽标的失败原因：提示 OneOCR 组件缺失就确认已装「截图工具」，或接受自动回退的 WinOCR。

**Q：徽标显示「识别到 N 处，但都被置信度阈值滤掉了」？**
把 `LiveTextMinConfidence`（默认 0.45）调低到 0.3～0.2；也可把 `LiveTextOcrQuality` 调到 2（Best）换更高的原始置信度。

**Q：识别语言不对、英文句子被拆碎？**
识别语言与界面语言是两回事：编辑 `LiveTextOcrLanguages`（默认 `auto` 按内容走，可钉为 `zh-Hans,en` 等优先级）。中英混排靠 `LiveTextOcrMultilingual`（默认开），误判多时可关。想换的只是按钮菜单语言 → 见「界面语言」。

**Q：PDF 窗口为什么是这个尺寸？整页怎么才铺满？**
打开时按**首页宽高比 + 左侧缩略图栏宽度**向宿主申请窗口（上限为光标所在显示器工作区的 80%），所以整页适配（contain）能真正铺满正文区、上下不留白；旋转、`Ctrl+滚轮` 可随时调整。

**Q：副屏上预览窗口过大 / 超出屏幕？**
已修复：窗口尺寸按**光标所在显示器**的工作区计算（`TargetWorkArea`），不再按主屏，副屏较小也不会超界。若仍遇到请先升级到 1.0.2。

## 已知限制

- **OneOCR 是未公开接口**（截图工具内部组件），宿主工具后续改版可能失效 → 运行时自动回退 WinOCR；组件定位依赖商店注册信息（WindowsApps 默认 ACL 下普通用户不可枚举目录，只能按完整路径读取）。
- 9px 级小字：OneOCR 弱于 PaddleOCR（同机同图实测 9/12 vs 11/12；PaddleOCR 为实验路线，不随包发布）。
- 扫描页 OCR 质量受原图制约（对比度、倾斜、噪点）；可试 `LiveTextOcrBinarize` / `LiveTextOcrMultiPass`。
- 包体约 25 MB / 122 文件：内含 x64 pdfium（BSD-3-Clause）与 Magick.NET 等原生库，已剔除 x86/arm64。
- 拉丁词内字符边界按词框比例插值切分；CJK 逐字成词，选区精确。
- 动图（GIF/APNG 等）跳过自动识别；加密 PDF 暂不支持输入密码。
- 该 pdfium 构建的 `FPDFText_GetRect` 恒失败，文本层改用 `FPDFText_GetCharBox`（已在代码注明）。
- PDF 页面固定按 144 DPI 渲染后缩放，超高倍放大文字略糊（可按需改高 DPI）。

## 开发附录

### 仓库与结构

- 解决方案 `QuickLook.Plugin.LiveText.sln`；仓库原名 `QuickLook.Plugin.ImageViewer-with-LiveText`，已随插件更名（GitHub 旧地址自动重定向）；程序集与根命名空间仍是 `QuickLook.Plugin.ImageViewer`（设置命名空间同名）。
- 入口 `Plugin.cs`：`CanHandle` = 图片扩展名表 + PDF `%PDF` 文件头魔数双重校验；`Priority = int.MaxValue` 同时接管图片与 PDF。

```
├── Plugin.cs                              # 入口：接管判定与优先级
├── ImagePanel.* / ImagePanel.LiveText.cs  # 图片预览与识别编排（缓存/重映射/徽标）
├── PdfLiveTextPanel.xaml(.cs)             # PDF 面板：翻页/缩略图栏/旋转/整页适配/页图复制
├── TargetWorkArea.cs                      # 光标所在显示器工作区（多显示器窗口适配）
├── LiveText/
│   ├── OneOcrNative.cs / OneOcrEngine.cs  # OneOCR P/Invoke（未公开 ABI）
│   ├── WindowsOcrEngine.cs                # WinOCR 兜底
│   ├── OcrEngineFactory.cs / OcrOptions.cs / OcrImagePreprocessor.cs
│   ├── TextRegion.cs / TextSelectionManager.cs / TableText.cs  # 选区与表格 TSV
│   ├── LiveTextOverlay.xaml(.cs)          # 透明叠加层：命中/高亮/右键菜单/快捷键
│   ├── StatusBadge.xaml(.cs)              # 图/PDF 共用左上角徽标
│   ├── LiveTextSettings.cs / Localization.cs
│   └── Pdf/ PdfiumNative.cs / PdfDocumentModel.cs  # pdfium 渲染 + 文本层
├── AnimatedImage/ Webview/                # 图片解码与 lottie/svg/svga（沿用原 ImageViewer）
├── scripts/                               # 部署、打包、发布脚本（UTF-8 BOM + CRLF）
├── tools/                                 # 开发冒烟/基准控制台工具（见下表）
└── docs/                                  # 调研与基准记录
```

### 构建命令

```powershell
./scripts/update-deps.ps1        # 拉取 QuickLook.Common、HtmlViewer 到 deps/
./scripts/fetch-pdfium.ps1       # 获取 pdfium.dll（约 30MB，不入库；优先从本机 QuickLook 复制）
dotnet build QuickLook.Plugin.LiveText.sln -c Release
./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart   # 组包并装进本机 QuickLook
./scripts/pack-qlplugin.ps1 -Version 1.0.2                           # 发布包：dist\QuickLook.Plugin.LiveText-1.0.2.qlplugin
```

- `pack-plugin.ps1` 带**构建产物时效检查**：源码比 DLL 新会直接报错（防静默部署旧版本），确认无误可加 `-AllowStale`；
- `pack-qlplugin.ps1`：`.qlplugin` 就是 ZIP（宿主 `PluginInstaller` 规范）——根目录必须带 `QuickLook.Plugin.Metadata.config`（Namespace 以 `QuickLook.Plugin.` 开头）、插件文件平铺根目录；发布包只保留 x64 原生库。

### 发布（publish-release.ps1）

```powershell
$env:GHTOK=<github token>; $env:GTOK=<gitea token>
./scripts/publish-release.ps1 -Version 1.0.3                  # GitHub + Gitea 双端发布
./scripts/publish-release.ps1 -Version 1.0.2 -Targets github  # 只补一端
```

在两端创建 tag `v<版本>` 的 release 并上传 `.qlplugin` 资产；`-Targets both|github|gitea` 可只补一端。已固化的坑：PS 5.1 的 `Invoke-RestMethod` 按 ANSI 代码页编码中文正文（必须转 UTF-8 字节数组再发）；Gitea 改 release 必须 PATCH（POST 到 `/releases/{id}` 返回 405）且 create 也吞非 ASCII 正文（建后需再 PATCH）；Windows curl 不认 MSYS `/tmp`（临时文件写 `%TEMP%`）；`dist/` 被 gitignore，跨机补发时资产从对端 release 下载（字节可比对）。

### 开发工具（tools/）

| 工具 | 用途 |
|---|---|
| `dispatch-test` | 复刻宿主 PluginManager 的排序/CanHandle，验证「谁接管了这个文件」 |
| `panel-smoke` | 无头 WPF PDF 面板冒烟：翻页、旋转（顺带复制当前页，验证选区随旋转） |
| `pdf-probe` | PDF 探针：页面渲染、文本层 dump、OCR 验证、把图片包成扫描版 PDF |
| `image-smoke` | 图片预览冒烟：走 Init/Prepare/View 自动识别，读徽标与区域数 |
| `locator-test` | OneOCR 定位冒烟：WinRT PackageManager 枚举 ScreenSketch 包、校验三件套缓存 |
| `copy-check` | 反射加载插件校验复制链路输出（表格/段落统一入口回归） |
| `ocr-bench` | 识别基准：同一批样张跑多模式（docs/ocr-bench-results.md 的来源） |
| `oneocr-spike` / `ocr-spike` | OneOCR ABI 探活 / PaddleOCR（实验）探活 |
| `ocr-table` / `table-fmt` / `para-test` | 表格 TSV 端到端、判定用例集、段落重排验证 |
| `plugin-load-test` | 图片插件 dll 加载/实例化冒烟 |

### 脚本坑位（必读）

- `scripts/` 下的部署/打包脚本必须保持 **UTF-8（带 BOM）+ CRLF**：Windows PowerShell 5.1 对无 BOM 脚本按系统 ANSI 代码页（本机为 GBK）解析，中文提示与异常消息会成乱码——编辑、重命名时别把 BOM 弄丢；
- 备份目录绝不能留在插件扫描根内（同名程序集多路径加载 → WPF 资源错误、预览闪退），统一放 `QuickLook\_plugin-backups\`；
- 插件本体保持 AnyCPU：宿主 64 位进程 JIT 后即 x64，OneOCR/pdfium 均可进程内加载。

## 致谢

- [QuickLook](https://github.com/QL-Win/QuickLook) — 宿主与插件框架
- [pdfium](https://pdfium.googlesource.com/pdfium/) / [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) — PDF 渲染（BSD-3-Clause）
- [Magick.NET](https://github.com/dlemstra/Magick.NET) — 图像处理
- [Coxxs/sp-oneocr](https://github.com/Coxxs/sp-oneocr)、[AuroraWright/oneocr](https://github.com/AuroraWright/oneocr) — OneOCR ABI 逆向参考

## 许可证

[GNU General Public License v3.0](LICENSE)。随包分发的 pdfium 为 BSD-3-Clause。
