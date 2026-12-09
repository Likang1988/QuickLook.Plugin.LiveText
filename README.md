# QuickLook.Plugin.ImageViewer with Live Text

给 [QuickLook](https://github.com/QL-Win/QuickLook) 的图片查看插件加上**实况文本**：预览图片时直接拖选图片里的文字、`Ctrl+C` 复制，
和 Windows 11「照片 → 扫描文本」、微信图片文字、macOS Live Text 的体验一致——**打开即能选，画面零变化**。

> 本仓库是在原版 `QuickLook.Plugin.ImageViewer` 基础上增强的分支。识别引擎默认复用 Windows 截图工具（Snipping Tool）
> 内置的 **OneOCR** 模型：随系统预装、离线可用、不需分发任何模型文件。

## ✨ 特性

### 实况文本

- **打开即可选**：图片显示后自动后台识别，不需要点任何按钮（`LiveTextAuto`，默认开）
- **画面零变化**：不压暗、不加遮罩、不弹状态条，识别前后视觉一致（`LiveTextDim` 默认关）
- **字符级选择**：单击定位、拖拽按字符选、双击选词、三击选行；部分选中的词只高亮被选中的字
- **快捷键**：`Ctrl+A` 全选、`Esc` 取消、`Ctrl+C` 复制
- **右键菜单**：复制文本 / **段落复制（智能排版）** / 合并多行复制 / 全选 / 取消选择 / 关闭文字识别
- **段落复制**：把 OCR 按视觉行切开的文字并回真实段落（段间距、句末标点、首行缩进、序号项目符号多重判据），
  粘贴到 Word 不用再手工调行；表格按单元格断行保留结构
- **跟手**：滚轮缩放、滚动、旋转、反色后识别框与选区自动重映射，**选区不丢**
- **不挡操作**：拖文字=选字，拖空白=平移图片；右上角工具栏默认隐藏，鼠标移过去才淡入
- **单一入口**：原来的「实况文本」按钮已移除（自动识别后无必要），开关在右键菜单最下方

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
| 分发体积 | 0 | **0（系统自带）** | ~336MB |

OneOCR 与 Windows 11 照片应用「扫描文本」同源（`oneocr.dll` + `oneocr.onemodel` + `onnxruntime.dll`），
首次使用时复制到 `%LOCALAPPDATA%\QuickLook\LiveText\oneocr`（约 110MB，不联网）。
调研与 ABI 细节见 [docs/live-text-research.md](docs/live-text-research.md)，基准数据见 [docs/ocr-bench-results.md](docs/ocr-bench-results.md)。

## 📖 使用

1. 在资源管理器中选中图片，按空格用 QuickLook 预览
2. 图片显示后约 0.2–0.5 秒即可直接拖选文字（无任何按钮/弹窗）
3. `Ctrl+C` 或右键「复制文本」得到选中内容
4. 想按自然段复制：右键「**段落复制（智能排版）**」；表格/单段落压平用「合并多行复制」
5. 临时不想识别：右键 →「关闭文字识别」（菜单最下方），再右键可重新开启

| 鼠标/键盘操作 | 效果 |
|---|---|
| 单击文字 | 定位光标 |
| 拖拽文字 | 按字符选择 |
| 双击 / 三击 | 选词 / 选行 |
| 拖拽空白 | 平移图片 |
| 滚轮 | 缩放（选区与识别框跟随） |
| 鼠标移到右上角 | 工具栏淡入（另存为/反色/信息/旋转/背景色） |
| 右键 | 复制/段落复制/合并多行/全选/取消选择/识别开关 |

## ⚙️ 配置项

命名空间 `QuickLook.Plugin.ImageViewer.LiveText`（QuickLook 设置存储）。常用项：

| 键 | 默认 | 说明 |
|---|---|---|
| `LiveTextAuto` | `true` | 打开图片即自动识别 |
| `LiveTextDim` | `false` | 识别后压暗背景（老版高亮效果） |
| `LiveTextOcrEngine` | `oneocr` | `oneocr` 或 `winocr`（Windows.Media.Ocr 兜底） |
| `LiveTextOcrLanguages` | `auto` | `auto`，或 `zh-Hans,en` 这类优先级串 |
| `LiveTextOcrQuality` | `1` | 0=Fast / 1=Balanced / 2=Best |
| `LiveTextOcrMultiPass` | `true` | 多路预处理（灰度/OTSU/反色）取净新增框 |
| `LiveTextMinConfidence` | `0.45` | 行置信度阈值（OneOCR 用词级置信度均值） |
| `LiveTextMaxImageSize` | `2600` | 送识别前长边上限；小图会自动 2x 放大再识别 |
| `LiveTextEnableCache` | `true` | 按「文件+选项」指纹缓存结果（LRU 5） |
| `LiveTextMinTextHeight` | `24` | 目标字高（px），低于它允许 Fant 放大重识别 |

## 🛠️ 架构

```
QuickLook.Plugin.ImageViewer/
├── LiveText/
│   ├── IOcrEngine.cs             # 引擎接口
│   ├── OneOcrNative.cs           # OneOCR P/Invoke：组件定位/复制、RunOcrPipeline、行与词结果
│   ├── OneOcrEngine.cs           # OneOCR 引擎（词级 TextRegion、小图 2x、行置信度=词均值）
│   ├── WindowsOcrEngine.cs       # Windows.Media.Ocr 兜底 + 多路预处理 + 行聚合
│   ├── OcrImagePreprocessor.cs   # 缩放/灰度/百分位拉伸/OTSU/反色/分块
│   ├── OcrResultCache.cs         # OCR 结果 LRU 缓存
│   ├── TextRegion.cs             # 区域模型（行号、词序、框、置信度）
│   ├── TextSelectionManager.cs   # 字符级选区 + 段落重排（GetSmartParagraphText）
│   ├── LiveTextOverlay.xaml(.cs) # 透明叠加层：命中测试、选区高亮、右键菜单
│   └── LiveTextSettings.cs       # 设置项
├── AnimatedImage/                # 动图解码（gif/apng/webp…）
├── Webview/                      # 网页类文件
├── ImagePanel.xaml(.cs)          # 主界面：自动识别入口、缩放重映射、工具栏悬停
└── Plugin.cs                     # QuickLook 插件入口
```

识别链路：`ImageLoaded` → 指纹查缓存 → `IOcrEngine.RecognizeDetailedAsync`（OneOCR，输入 BGRA 位图）→
坐标按「引擎坐标 → 位图 DIP → 视觉树变换」映射到 overlay → 选择器以 `(LineIndex, WordIndex, 字符偏移)` 记录选区。
缩放/滚动只重映射不重识别；旋转/反色/换图才作废重识别。

## 🔨 构建与部署

环境：Windows 10/11 x64、.NET Framework 4.6.2、.NET SDK 6+、QuickLook 4.5。

```powershell
# 1) 拉取依赖（QuickLook.Common、HtmlViewer），见 deps/README.md
./scripts/update-deps.ps1

# 2) 构建
dotnet build QuickLook.Plugin.ImageViewer.sln -c Release

# 3) 打包 + 安装到便携版 QuickLook 并重启宿主
./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart -QuickLookDir 'D:\PortableApps\QuickLook'
```

**部署约定（踩过坑，务必遵守）**：

- 插件文件夹名必须带点：`QuickLook.Plugin\QuickLook.Plugin.ImageViewer`（QuickLook 只扫描 `QuickLook.Plugin.*`）
- 旧版备份放 `QuickLook\_plugin-backups\`，**不能留在插件扫描根内**——同名程序集被多路径加载会让 WPF 报
  「组件不具有由 URI 识别的资源」，表现为空格预览闪退
- 插件目录里不能出现嵌套的 `QuickLook.Plugin\` 子树（打包脚本已剔除）
- 插件保持 **AnyCPU**：宿主是 64 位进程时 JIT 成 x64，OneOCR 正常加载；不要单独钉 `PlatformTarget=x64`
- `scripts/pack-plugin.ps1` 必须保留 UTF-8 BOM（Windows PowerShell 5.1 否则按 GBK 解析中文注释报错）

### 开发工具（tools/）

| 目录 | 用途 |
|---|---|
| `ocr-bench` | net462 控制台：生成合成 OCR 样张、跑引擎、算行覆盖率与 CER |
| `oneocr-spike` | OneOCR P/Invoke 探针：验证 ABI、置信度分布、词框间距 |
| `para-test` | 引用插件工程，离线验证段落重排效果 |
| `plugin-load-test` | WPF 探针：加载插件 dll 并实例化 ImagePanel，验证构建产物可加载 |

## 🐛 已知限制

- **OneOCR 是未公开接口**：微软改版截图工具可能改动导出/模型 key，届时回退 `Windows.Media.Ocr`（`winocr`）
- **极小字**：9px 级约 9/12 行（PaddleOCR 11/12），普通文档/截图不受影响
- **表格**：段落复制按单元格断行保留结构，不压平；需要压平用「合并多行复制」
- **拉丁词内字符**：按等宽比例插值切分，比例字体下选区边缘可能偏半字符
- **动图**：跳过自动识别（逐帧识别无意义）
- **系统要求**：OneOCR 需 Windows 11 自带截图工具；缺失时自动回退 Windows OCR（Windows 10 1903+）

## 🩺 故障排除

| 现象 | 排查 |
|---|---|
| 空格预览闪退/回到文件信息窗 | 插件目录内是否有 `.bak-*` 同名副本或嵌套 `QuickLook.Plugin\`；备份移到 `_plugin-backups` 后重启宿主 |
| 能预览但不能选字 | 检查 `%LOCALAPPDATA%\QuickLook\LiveText\oneocr` 三件套是否齐全；缺则删目录让插件重新复制 |
| 状态条提示"识别到 N 处但被置信度滤掉" | `LiveTextMinConfidence` 偏高，降到 0.35 试 |
| 识别很慢 | 调小 `LiveTextMaxImageSize`；超大扫描件可临时右键关闭识别 |

## 🔮 计划

- [ ] 框选一块区域直接取词（Text Grab / PowerToys 式）
- [ ] 表格识别后转 Markdown/TSV
- [ ] 可选 PaddleOCR 后端（极致小字精度，约 336MB 可选安装）
- [ ] 可视化设置面板（目前改配置键）

## 🙏 致谢

- [QuickLook](https://github.com/QL-Win/QuickLook) — 宿主与插件框架
- [Magick.NET](https://github.com/dlemstra/Magick.NET) — 图像处理
- [Coxxs/sp-oneocr](https://github.com/Coxxs/sp-oneocr)、[AuroraWright/oneocr](https://github.com/AuroraWright/oneocr) — OneOCR 未公开 ABI 的逆向参考
- [PaddleOCRSharp](https://github.com/raoyutian/PaddleOCRSharp) — PaddleOCR 实验后端

## 📄 许可证

[GNU General Public License v3.0](LICENSE)

---

**注意**：使用前请安装 QuickLook 主程序，并把插件放到 `QuickLook.Plugin\QuickLook.Plugin.ImageViewer`；
替换插件后需完全退出 QuickLook（托盘退出）再启动，宿主会影子复制插件目录。
