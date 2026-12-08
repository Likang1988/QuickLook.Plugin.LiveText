# OCR 识别率提升方案（当前瓶颈与改造顺序）

面向 v0.5 的实现：ImagePanel.PerformOcrAsync → WindowsOcrEngine.RecognizeTextAsync
→ OcrEngine.RecognizeAsync（Windows.Media.Ocr）。目标是先提升召回，再谈选择体验。

## 一、现状链路

1. PerformOcrAsync 用 RenderTargetBitmap(viewPanel, 2x) 抓当前显示画面；
2. ConvertToSoftwareBitmapAsync 把画面 PNG 编码后再解码成 SoftwareBitmap；
3. OcrEngine 用构造时挑定的识别器（优先 en）整图一次识别；
4. 结果按 Confidence = 1.0 填进 TextRegion，坐标除以 scaleFactor 回落到显示坐标。

## 二、根因（按影响排序）

| 编号 | 问题 | 证据 | 后果 |
|---|---|---|---|
| R0 | 抓屏链路先被 WPF Linear 缩放毁过一次 | ImagePanel.xaml.cs:55 默认 _renderMode = BitmapScalingMode.Linear，绑定到 viewPanelImage（ImagePanel.xaml:69）；PerformOcrAsync 再固定放大 2x | 原图先被 Linear 降采样（缩小时混叠、笔画粘连），再用 2x 把糊放大。OCR 拿到的图比原图差若干档。正解是绕开屏幕，用 WIC BitmapScaler + Fant 从原图重采样 |
| R1 | 输入是显示画面而不是原图 | PerformOcrAsync 渲染 viewPanel；_originalSource 拿到后从不用 | 「适应窗口」时文字像素被整倍率缩掉（4000px 截图显示成 800px，字高 28px → 5px，WinOCR 直接丢失）；工具栏与遮罩还引入噪声 |
| R2 | 语言策略写死英文（本机侥幸没踩中） | 初始化取 FirstOrDefault(StartsWith("en"))，PreferredLanguage 默认 "en"。实测本机 AvailableRecognizerLanguages 只有 zh-Hans-CN，回退 First() 恰好选中中文识别器 | 本机不是主因；换一台装了多语言包的机器，回退顺序会把英文挑走，中文图立刻崩。语言要显式策略而不是靠运气 |
| R3 | 零预处理 | 除固定 2x 外无灰度/对比度/锐化/倍率自适应 | 低对比浅灰字、暗底白字、抗锯齿小字全废 |
| R4 | 大图不分块，限制形同虚设 | LiveTextSettings.MaxImageSize（默认 2048）从未被引用 | 长边过大的图易抛异常，被 catch 静默吞成空列表 → 表现为「一个词都没识别出来」 |
| R5 | 失败与质量都不可见 | Confidence 硬编码 1.0；异常只 Debug.WriteLine | MinConfidence 过滤无效；无法区分「真没字」与「识别失败」 |
| R6 | 重复识别、UI 卡顿 | 每次点击重新抓屏；EnableCache 同样未实现 | 大图反复付全图代价；RenderTargetBitmap.Render 跑在 UI 线程 |

## 三、改造顺序

### P0-a 原图直送 + 坐标回映射（收益最大）

- OCR 输入改用解码后的原图 _originalSource（超限时按 MaxImageSize 只降采样到长边 2600px，绝不放大）；
- 识别结果保持原图坐标系，交给 overlay 前做一次线性映射：
  显示坐标 = 图片左上角在 overlay 中的偏移 + 原图坐标 ×（ZoomFactor × 源 DIP/像素比）；
  图片矩形从 viewPanelImage（AnimatedImage，带 ScaleTransform 的 LayoutTransform）取
  TransformToVisual 结果，不自己重算 zoom-to-fit；
- _rotationAngle 非 0 时映射再套一层 90° 旋转矩阵（当前实现对旋转后的图完全错乱）。

### P0-b 语言自动与双识别器投票

- 新增设置 OcrLanguages：auto（默认）或显式列表；
- auto 顺序：UI 文化 → zh-Hans → en，取系统已装语言里第一个命中的；
- 中英混排：同图跑 zh-Hans 与 en 两个识别器，按 bbox IoU 去重，同区域保留 CJK 匹配度更高的一版，再按行重排。

### P1 预处理管线（新文件 LiveText/OcrImagePreprocessor.cs）

全部走 WIC（BitmapDecoder + BitmapTransform + BitmapScaler，插值用 BitmapInterpolationMode.Fant）：

1. 倍率自适应：用首次识别的 Line 高度中位数估字高（无结果时按 min(w,h)/40 猜），目标字高 ≥ 24px，倍率上限 3，总像素上限 8M；
2. 灰度 + 百分位（2%~98%）线性拉伸；可选 OTSU 二值化（默认关，扫描件用）；
3. 暗底白字：灰度中位数偏暗时反色重试一次，取词数多的结果；
4. 分块：长边 > 2600 切 2×2 带 10% 重叠，坐标平移回原图后合并去重。

### P2 可观测与缓存

- TextRegion.Confidence 改为启发式打分（词长、字符集一致性、bbox 面积与长宽比合理性），让 MinConfidence 真正生效；
- 每次识别输出结构化日志：语言、倍率、分块数、词数、耗时、是否反色，并把「识别到 N 处」用 overlay 已有的 ShowStatus 显示；
- 实现 EnableCache：键 = 文件哈希 + 语言 + 倍率 + 二值化开关，值 = 原图坐标系的 TextRegion 列表（缩放窗口只需重映射，不必重新识别）。

## 四、验收方式

新增 tools/ocr-bench 控制台（net462，引用同一套 LiveText 源码，不参与插件打包）：
对图集目录逐图打印「词数 / 行数 / 是否反色 / 耗时」，并把识别文本落成 .txt 便于 diff。

- 图集至少覆盖：① 中文屏幕截图 1920×1080；② 同图缩到 800px；③ 暗底白字终端截图；④ 4000px 长图；⑤ 中英混排文档照；
- 门槛：②③④ 当前为 0 或接近 0 的用例必须出词；① 词数召回相对 v0.5 基线 ≥ +30%；⑤ 中文段落不再整句丢字；
- 每项改动独立提交，附 before/after 的 bench 输出。

## 五、引擎本身的上限与换后端判据

Windows.Media.Ocr 是微软为「屏幕取词」场景训练的：PowerToys Text Extractor（Win+Shift+T）与放大镜都以它作底座。印刷体、水平排布、字高足够、对比正常的截图与扫描件上，它并不弱。硬边界是：

- 不返回置信度，OcrWord 只有 Text 与 BoundingRect，后处理分数只能自造；
- 不做倾斜校正、版面与表格分析、竖排；一个识别器一种语言，中英混排各自偏科；
- 受 OcrEngine.MaxImageDimension 限制，超大图必须自行分块；
- 精度随字高衰减很陡：24px 是可用起点，12px 以下基本只出噪声。

所以顺序是：先修链路（R0/R1/R4），再谈换后端。修完仍不达标的场景——拍照文档倾斜透视、手写、表格结构、极小字、暗底多语种——才是换后端的理由。

### 第二后端候选（必须能在 .NET Framework 4.6.2 进程内跑，不引 Python）

| 引擎 | 形态 | 中文 | 置信度 | 代价 |
|---|---|---|---|---|
| Windows.Media.Ocr | 系统内置 | 取决于已装 OCR 语言包 | 无 | 零依赖零体积，即当前实现 |
| Tesseract 5（Tesseract NuGet） | 本地，native x86/x64 | 需 chi_sim traineddata，中等 | 有 | Apache-2，模型几 MB，预处理得自带 |
| PaddleOCR / RapidOCR（ONNX Runtime） | 本地，Det+Rec(+Cls) | 开源第一梯队 | 有 | Apache-2，模型 15~30 MB，CPU 单图数百 ms 到 2s |
| Azure AI Vision Read 3.x | 云 | 好 | 有 | 计费，图片出网 |

落地方式：IOcrEngine 接口现成，加一个 LiveText/OcrEngineFactory，按设置 OcrBackend = winocr / tesseract / rapidocr 分派，WinOCR 保留为零依赖兜底。

### 判据

同一批样张三后端各跑一遍，记录词数、CER、耗时、峰值内存。只有修完链路后 WinOCR 仍在关键样张上低于可用线（人工判读：目标段落能出词、乱码率可接受），才引入 PaddleOCR 后端。
