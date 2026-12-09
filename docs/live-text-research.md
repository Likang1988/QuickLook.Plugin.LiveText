# 实况文本类功能的开源方案调研（2026-12-09）

结论先说：**问题在引擎，不在链路**。当前用的 Windows.Media.Ocr 对稠密中文文档识别能力明显不足；
换用 PaddleOCR（PP-OCRv6 small）在完全相同的样张上，中文段落、表格数字全部读对，9px 小字从 0/12 行提升到 11/12 行。

## 一、调研对象

### 引擎层

| 项目 | 许可 | 形态 | 与本项目的契合度 |
|---|---|---|---|
| [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR)（PP-OCRv5/v6） | Apache-2.0 | 检测(DB)+方向分类+识别，输出行级四点框 | 工业界中文识别事实标准，Umi-OCR 等均基于它 |
| [PaddleOCRSharp](https://github.com/raoyutian/PaddleOCRSharp) | Apache-2.0 | .NET 封装（P/Invoke 到 PaddleOCR.dll），nupkg 明确支持 net40…net481、Windows x64、离线 | **可直接在 net462 插件里用**，自带 PP-OCRv5/v6 模型 |
| [Sdcb.PaddleOCR](https://github.com/sdcb/PaddleSharp) | Apache-2.0 | netstandard2.0 + OpenCvSharp4 + PaddleInference | 同样可用，API 更现代，原生依赖更大 |
| [RapidOCR](https://github.com/RapidAI/RapidOCR) | Apache-2.0 | PaddleOCR 模型的 ONNX 版本 | 体积可压到 ~50MB，但需自行实现 DB 后处理/CTC 解码 |
| [Text Grab](https://github.com/TheJoeFin/Text-Grab) | MIT | WPF 应用，多引擎（Windows OCR / Tesseract） | **PowerToys Text Extractor 即基于它**，交互设计值得抄 |
| [Umi-OCR](https://github.com/hiroi-sora/Umi-OCR) | MIT | Python/Qt，PaddleOCR | 截图识字 + 段落合并的产品化参考 |
| [PowerToys Text Extractor](https://learn.microsoft.com/windows/powertoys/text-extractor) | MIT | WinRT OCR + 全屏框选 | 系统级交互范本 |
| macOS Live Text（Vision） | 闭源 | 端侧模型 | 交互目标：行级高亮、拖选、双击选词/三击选段 |

### 关键洞察

1. **两阶段流水线**（检测 → 识别）是现代 OCR 的通用结构：检测器给出**行级多边形**，
   识别器逐行输出文本与分数。这天然就是"按行组织"的版面单元，正好解决我们之前
   逐词框选择碎、段落合并难的问题。
2. Windows OCR 是单阶段弱模型：中文稠密小字、表格数字基本不可用（实测见下）。
3. 交互上，"整图 overlay 逐词拖选"不是唯一解，**框选一块区域直接复制**（PowerToys /
   Text Grab / Umi-OCR 截图 OCR）在真实使用里更稳，应该作为并行入口。

## 二、实测（本机，完全相同的样张）

环境：Windows 11 24H2，AMD Threadripper PRO 7995WX（96C，AVX512），PaddleOCRSharp 6.2.0 + PP-OCRv6 small，CPU 8 线程。

| 样张 | Windows OCR（现方案，3 路并集） | PaddleOCR |
|---|---|---|
| 02-zh-small（800×450，字高约 9px） | 0/12 行 | **11/12 行** |
| 05-mixed（1600×1000 中英混排） | 10/12 行 | **12/12 行** |
| 04-long（4000×2600） | 11/12 行 | **12/12 行** |
| 01-zh-1080（1920×1080） | 7/12 行 | 12 行全部检出 |
| 用户真实样张（818×1212 文档截图） | 整段乱码（"个．1398×1977：页“币O识另刂到309处…"） | **58 行 490 字，段落与表格数字全部可读** |

用户样张的关键片段（PaddleOCR 输出）：

    2026年01月-2026年06月，构建仿自然风、嗅觉舒适性评价等模型，开展空间声景观优化策略及技术研究；
    序号 费用类型 2025年度 2026年度 2027年度 小计 备注
    设备费 0 18.5 0 18.5
    材料费 112 113.4 111 336.4
    外部协作费 60 65 80 205.0

耗时：单图 0.6–2.3s（含首图冷启动），引擎初始化约 1s 级；96 核机器上可调线程数，
再叠加结果缓存，交互可接受。

## 三、体积账

完整运行时输出目录约 **394MB**：

| 文件 | 体积 |
|---|---|
| paddle_inference.dll | 90MB |
| mklml.dll | 89MB |
| inference（PP-OCRv5/v6 全套模型） | 79MB |
| opencv_world470.dll | 61MB |
| paddle_yt_phi.dll | 44MB |
| mkldnn.dll | 27MB |
| libiomp5md.dll | 1.7MB |
| PaddleOCR.dll | 0.9MB |

可裁剪方向：只保留 PP-OCRv6 small 的 det/rec + cls（模型目录可从 79MB 压到约 25MB），
不入库无关语言模型。**mklml.dll 实测不可删**：移除后 Paddle 报动态库加载失败（paddle_yt_phi 动态加载 phi 后端），
故体积下限约 90+89+27+61+44+25 ≈ 336MB。

## 四、落地方案

### P0 引擎替换（收益最大）
- 新增 `PaddleOcrEngine : IOcrEngine`，直接用行级 `TextBlock`（四点框 + Score）构造 `TextRegion`；
- 插件平台改为 **x64**（Paddle 运行时仅 Windows x64；QuickLook 宿主本身是 x64 进程，可行）；
- `pack-plugin.ps1` 负责把 PaddleOCR.dll + 原生依赖 + inference 目录装配进插件目录；
- 设置项 `OcrEngine = paddle | winocr`，Windows OCR 保留为零依赖兜底。

### P1 交互（借鉴 Live Text / Text Grab / PowerToys）
- 行级高亮：单击选整行、双击选整段（按行距与缩进聚类）、拖拽选行区间；
- **新增「框选取词」入口**：在图上拖一个矩形 → 只对该区域识别（内部 2x 放大后送引擎）→ 直接写剪贴板；
- 状态条显示引擎、行数、耗时、缓存命中。

### P2 版面增强
- 段落合并：行距 + 首行缩进 + 标点启发式；
- 表格：PaddleOCRSharp 自带 `PaddleStructureEngine`，可作为"表格转文本"选项；
- 缓存键加入引擎标识与模型版本。

## 五、风险与决策点

- **分发体积**：从约 20MB 涨到 250–400MB（裁剪后仍约 200MB+）。这是最大代价。
- 首次调用有 1–3s 冷启动（引擎初始化），可在图片加载后预热。
- 原生 DLL 依赖 VC++ 运行库（包内自带 msvcp140 系列，随包分发）。
- 仅 x64；AVX2 指令集要求（本机满足；老机器需检测后回退 Windows OCR）。

**备选**：若不能接受体积，可走 RapidOCR ONNX 路线（约 50MB），代价是要自己实现
DB 后处理与 CTC 解码，工作量明显大于直接接 PaddleOCRSharp。

## 六、更优解：复用系统内置 OneOCR（2026-12-09 追加，已落地）

Windows 11 的**截图工具**（Microsoft.ScreenSketch）与**照片应用的"扫描文本"**用的是微软自家的 OneOCR 模型，
随系统预装、离线可用：

    C:\Program Files\WindowsApps\Microsoft.ScreenSketch_<ver>_x64__8wekyb3d8bbwe\SnippingTool\
        oneocr.dll        40.7MB   （导出 CreateOcrPipeline/RunOcrPipeline/GetOcrLine* 等 23 个函数）
        oneocr.onemodel   58.4MB
        onnxruntime.dll   15.2MB

开源参考实现揭示了未公开 ABI 与模型 key：Coxxs/sp-oneocr（C++）、AuroraWright/oneocr（Python ctypes）。
本项目已按同一 ABI 用 P/Invoke 直连，**不下载、不分发模型**（首次使用把 3 个文件复制到
%LOCALAPPDATA%\QuickLook\LiveText\oneocr），截图工具缺失时自动回退 Windows OCR。

### 三引擎实测对比（同一批样张）

| 样张（12 行真值） | Windows OCR | OneOCR | PaddleOCR |
|---|---|---|---|
| 01-zh-1080 | 7/12 | **12/12** | 12/12 |
| 02-zh-small（9px 字高） | 0/12 | **9/12** | 11/12 |
| 03-dark-term | 8/12 | **12/12** | 12/12 |
| 04-long-4000 | 11/12 | **12/12** | 12/12 |
| 05-mixed-1600 | 10/12 | **12/12** | 12/12 |
| 合计 | 36/60 | **57/60** | 59/60 |
| 单图耗时 | 0.1–0.4s | **0.17–0.38s** | 0.6–2.3s |
| 分发体积 | 0 | **0（系统自带）** | ~336MB |

结论：**OneOCR 是默认引擎**（精度接近 PaddleOCR、快 3–6 倍、零体积），PaddleOCR 仅作为需要极致
小字精度的可选后端，Windows OCR 作为兜底。

实现：LiveText/OneOcrNative.cs（P/Invoke + 组件定位/复制）+ LiveText/OneOcrEngine.cs（IOcrEngine），
设置项 LiveTextOcrEngine = oneocr | winocr。

**平台注意事项**：QuickLook 宿主进程是 64 位（加载 QuickLook.Native64.dll），插件保持 AnyCPU 即可随宿主 JIT 成 x64，
不要给插件单独钉 PlatformTarget=x64——曾经这样改过一次，导致预览闪退（同目录多份同名程序集叠加时 WPF 资源解析失败，
现场报“组件不具有由 URI 识别的资源”）。此外 **QuickLook.Plugin 扫描根里不能放 .bak 备份目录**，
否则同名 ImageViewer 程序集会被从多个路径加载；备份请放 `QuickLook\_plugin-backups`（pack-plugin.ps1 已按此实现）。

## 七、参考链接

- PaddleOCRSharp: https://github.com/raoyutian/PaddleOCRSharp
- PaddleOCR（PP-OCRv6 说明）: https://www.paddleocr.ai/latest/version3.x/algorithm/PP-OCRv6/PP-OCRv6.html
- Sdcb.PaddleOCR: https://github.com/sdcb/PaddleSharp
- RapidOCR: https://github.com/RapidAI/RapidOCR
- Text Grab: https://github.com/TheJoeFin/Text-Grab
- Umi-OCR: https://github.com/hiroi-sora/Umi-OCR
- PowerToys Text Extractor: https://learn.microsoft.com/windows/powertoys/text-extractor
