# QuickLook.Plugin.LiveText

给 [QuickLook](https://github.com/QL-Win/QuickLook) 的**第三方接管插件**：图片和 PDF 预览都可以直接拖选文字、`Ctrl+C` 复制，
对齐 Windows 11「照片 → 扫描文本」、微信图片、macOS Live Text 的体验——**打开即可选，画面零变化**。

- 图片：OneOCR（Windows 11 截图工具内置引擎，零下载）
- PDF：**全部接管**——有文本层的用 pdfium 直接读文本（精确、免费），扫描页退回 OCR
- 通过 `IViewer.Priority = int.MaxValue` 压过内置 `ImageViewer` / `PDFViewer`；两者保留，作为加载失败时的兜底

> **仓库**：本仓库原名 `QuickLook.Plugin.ImageViewer-with-LiveText`，已随插件更名为 **QuickLook.Plugin.LiveText**
> （GitHub 旧地址会自动重定向；本地目录、程序集、安装目录同名）。
>
> - GitHub：<https://github.com/Likang1988/QuickLook.Plugin.LiveText>
> - Gitea（内网）：<http://192.168.31.2:30000/likang/QuickLook.Plugin.LiveText>

## ✨ 特性

### 通用

- **打开即可选**：图片/PDF 显示后自动识别，不需要点按钮（`LiveTextAuto`，默认开）
- **画面零变化**：不压暗、不加遮罩；识别状态只用左上角浅底徽标一闪（几秒自动淡出，悬停可再现）
- **字符级选择**：单击定位、拖拽按字符选、双击选词、三击选行；`Ctrl+A` 全选、`Esc` 取消、`Ctrl+C` 复制
- **右键菜单**：复制文本 / **段落复制（智能排版）** / 全选 / 取消选择 / 关闭文字识别
- **表格复制（自动）**：选区是多行多列时按列排成 TSV（列间 `\t`、行间换行），粘到 Excel/WPS 直接落格；表格上方的单格标题行保留、缺格补空；双栏正文不会误判
- **段落复制**：把 OCR/PDF 的视觉行重新并回真实段落（段间距、句末标点、首行缩进、序号项目符号），
  粘贴进 Word 不用手工调行；表格按单元格断行保留结构
- **跟手**：缩放、滚动后识别框与选区自动重映射，选区不丢
- **不挡操作**：拖文字=选字，拖空白=平移；工具栏默认隐藏，鼠标移过去才淡入

### PDF（v2 新增）

| 场景 | 处理 |
|---|---|
| 有文本层的 PDF | pdfium `FPDFText_GetCharBox` 读字符框 → 行/词聚合 → 与 OCR 同构的选区（精确到字，无识别误差） |
| 扫描版 PDF（无文本层） | 页面按 144 DPI 渲染 → OneOCR → 词级区域 |
| 翻页 | 右上角 ◀ ▶、`PageUp/PageDown`、方向键、`Home/End` |
| 缩放 | 滚轮、`+`/`-`（LayoutTransform 缩放，区域坐标无需重映射） |
| 状态 | 左上角徽标「第 N/M 页 · 文本层/OneOCR/WinOCR · 区域数」：浅底深字、几秒后自动淡出（失败驻留 5 秒并写明原因），悬停左上角重现；图片预览共用同款（识别到 N 处 · 引擎 · 耗时） |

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

OneOCR 与 Windows 11 照片「扫描文本」同源（`oneocr.dll` + `oneocr.onemodel` + `onnxruntime.dll`），
首次使用时复制到 `%LOCALAPPDATA%\QuickLook\LiveText\oneocr`（约 110MB，不联网）。
调研见 [docs/live-text-research.md](docs/live-text-research.md)，基准见 [docs/ocr-bench-results.md](docs/ocr-bench-results.md)。

## 📖 使用

1. 选中图片或 PDF，按空格用 QuickLook 预览
2. 显示后约 0.2–0.5 秒即可拖选文字
3. `Ctrl+C` 或右键「复制文本」；按自然段复制用右键「段落复制（智能排版）」
4. 临时不想识别：右键 →「关闭文字识别」（菜单最下方）
5. PDF：`PageUp/PageDown` 翻页、滚轮缩放

## ⚙️ 配置项

命名空间 `QuickLook.Plugin.ImageViewer.LiveText`（QuickLook 设置存储）：

| 键 | 默认 | 说明 |
|---|---|---|
| `LiveTextAuto` | `true` | 打开即自动识别 |
| `LiveTextDim` | `false` | 识别后压暗背景 |
| `LiveTextOcrEngine` | `oneocr` | `oneocr` 或 `winocr` |
| `LiveTextOcrQuality` | `1` | 0=Fast / 1=Balanced / 2=Best |
| `LiveTextMinConfidence` | `0.45` | 行置信度阈值（OneOCR 用词均值） |
| `LiveTextMaxImageSize` | `2600` | 送识别前长边上限 |
| `LiveTextEnableCache` | `true` | OCR 结果缓存（LRU 5） |

## 🛠️ 架构

```
QuickLook.Plugin.LiveText/
├── LiveText/
│   ├── OneOcrNative.cs / OneOcrEngine.cs    # 截图工具 OneOCR（P/Invoke，未公开 ABI）
│   ├── WindowsOcrEngine.cs                  # Windows.Media.Ocr 兜底
│   ├── OcrImagePreprocessor.cs / OcrResultCache.cs
│   ├── TextSelectionManager.cs              # 字符级选区 + 段落重排
│   ├── LiveTextOverlay.xaml(.cs)            # 透明叠加层：命中/高亮/右键菜单
│   ├── LiveTextSettings.cs / OcrEngineFactory.cs
│   └── Pdf/
│       ├── PdfiumNative.cs                  # pdfium P/Invoke（渲染 + 文本层）
│       └── PdfDocumentModel.cs              # 页面渲染 / 字符框→TextRegion
├── PdfLiveTextPanel.xaml(.cs)               # PDF 阅读面板（翻页/缩放/OCR 兜底）
├── AnimatedImage/ Webview/ ImagePanel.*     # 图片预览（沿用原插件）
└── Plugin.cs                                # 入口：CanHandle(.pdf/图片) + Priority
```

## 📦 安装

### 方式一：.qlplugin 双击安装（推荐）

到 [Releases](https://github.com/Likang1988/QuickLook.Plugin.LiveText/releases) 下载
`QuickLook.Plugin.LiveText-<版本>.qlplugin`，双击预览 → 点 **Install** → 重启 QuickLook（托盘退出再启动）。
安装位置：`QuickLook\UserData\QuickLook.Plugin\QuickLook.Plugin.LiveText\`（便携版）。

> 要求：Windows 10/11 **x64**、QuickLook 4.5。发布包只带 x64 原生库（pdfium / OneOCR 均仅 x64）。

### 方式二：源码构建部署

见下方「构建与部署」。

## 🔨 构建与部署

环境：Windows 10/11 x64、.NET Framework 4.6.2、.NET SDK 6+、QuickLook 4.5。

```powershell
./scripts/update-deps.ps1        # QuickLook.Common、HtmlViewer
./scripts/fetch-pdfium.ps1       # pdfium.dll（30MB，不入库；优先从本机 QuickLook 复制）
dotnet build QuickLook.Plugin.LiveText.sln -c Release
./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart

# 打包成可双击安装的 .qlplugin（发布用）
./scripts/pack-qlplugin.ps1 -Version 1.0.1
```

**部署约定**：

- 插件 DLL/目录名 `QuickLook.Plugin.LiveText`（宿主只扫描 `QuickLook.Plugin.*.dll`）
- 默认装到**用户插件目录**：便携版 `QuickLook\UserData\QuickLook.Plugin\`，商店/新 cargo 版 `%APPDATA%\pooi.moe\QuickLook\QuickLook.Plugin\`（.qlplugin 安装也落这里），旧非便携版 `%LOCALAPPDATA%\QuickLook\QuickLook.Plugin\`；`pack-plugin.ps1 -Install` 按此顺序自动探测
- 备份放 `QuickLook\_plugin-backups\`，**不能留在插件扫描根内**（同名程序集多路径加载会让 WPF 报资源错误、预览闪退）
- 插件保持 **AnyCPU**（宿主在 64 位 Windows 上以 x64 运行，JIT 后 x64，OCR/pdfium 均可进程内加载）
- `scripts/pack-plugin.ps1` 必须保留 UTF-8 BOM（PowerShell 5.1 按 GBK 解析中文会炸）

### 开发工具（tools/）

| 目录 | 用途 |
|---|---|
| `dispatch-test` | 复刻宿主 PluginManager 的排序/CanHandle，验证「谁接管了这个文件」 |
| `panel-smoke` | 无头 WPF 冒烟：实例化 PDF 面板、跑 Dispatcher，检查渲染与区域数 |
| `pdf-probe` | PDF 探针：页面渲染、文本层 dump、OCR 验证、扫描版 PDF 生成 |
| `oneocr-spike` / `ocr-bench` / `para-test` | OneOCR ABI、OCR 基准、段落重排验证 |
| `plugin-load-test` | 图片插件 dll 加载/实例化冒烟 |

## 🐛 已知限制

- **OneOCR 是未公开接口**，截图工具改版可能失效 → PDF/图片面板运行时回退 `winocr`；组件定位靠商店注册信息（WindowsApps 默认 ACL 下普通用户不可枚举目录，只可按完整路径读文件）
- 该 pdfium 构建的 `FPDFText_GetRect` 恒失败，文本层改用 `FPDFText_GetCharBox`（已在代码注明）
- PDF 页面固定按 144 DPI 渲染后缩放；超高倍放大文字会略糊（可按需改高 DPI）
- 扫描页 OCR 受页面清晰度影响；9px 级小字约 9/12 行
- 拉丁词内字符按比例插值切分；CJK 单字成词，选区精确
- 动图跳过自动识别；PDF 加密文件暂不支持输入密码

## 🩺 故障排除

| 现象 | 排查 |
|---|---|
| 预览闪退/回文件信息窗 | 插件目录内是否有 `.bak-*` 同名副本或嵌套 `QuickLook.Plugin\` |
| PDF 打开报 "pdfium 打不开" | `deps/pdfium/pdfium.dll` 是否随插件部署（dist 里应有 30MB 的 pdfium.dll） |
| 图片/ PDF 没被本插件接管 | 用 `tools/dispatch-test` 查看 CanHandle 与优先级；确认没有更高的同名插件 |
| 能预览但选不了字 | 扫描页看左上角状态徽标的失败原因（悬停左上角可重现）；`%LOCALAPPDATA%\QuickLook\LiveText\oneocr` 三件套（约 110MB，插件从截图工具包自动复制，删了会自愈）缺则确认已装「截图工具」；两引擎都不行会写明原因 |

## 🙏 致谢

- [QuickLook](https://github.com/QL-Win/QuickLook) — 宿主与插件框架
- [pdfium](https://pdfium.googlesource.com/pdfium/) / [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) — PDF 渲染（BSD-3-Clause）
- [Magick.NET](https://github.com/dlemstra/Magick.NET) — 图像处理
- [Coxxs/sp-oneocr](https://github.com/Coxxs/sp-oneocr)、[AuroraWright/oneocr](https://github.com/AuroraWright/oneocr) — OneOCR ABI 逆向参考

## 📄 许可证

[GNU General Public License v3.0](LICENSE)。随包分发的 pdfium 为 BSD-3-Clause。
