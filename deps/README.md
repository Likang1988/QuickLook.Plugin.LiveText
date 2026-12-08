# deps —— 独立构建所需的上游依赖

本目录让仓库「clone 即可编译」。QuickLook.Plugin.ImageViewer.csproj 通过根目录
Directory.Build.props 里的属性（QLCommonProject / QLHtmlViewerProject / QLBuildOutput /
QLGitVersionFile）在两种布局间自动切换，因此这里的路径结构刻意保持：

```
deps/
├── QuickLook.Common/                                    ← 上游 QuickLook.Common 仓库
└── QuickLook.Plugin/QuickLook.Plugin.HtmlViewer/         ← 上游 QuickLook 主仓的子目录
```

deps/QuickLook.Plugin/QuickLook.Plugin.HtmlViewer 的 `..\..\QuickLook.Common` 正好指回
deps/QuickLook.Common，与上游主仓内的相对关系一致，两个工程文件都不用改。

## 出处

| 目录 | 上游仓库 | 取用提交 |
|---|---|---|
| QuickLook.Common | https://github.com/QL-Win/QuickLook.Common | `24a90b56147e3b7387bcf09445934bd52aa59226` |
| QuickLook.Plugin.HtmlViewer | https://github.com/QL-Win/QuickLook | `e64100e255fa2697b5e319ee1c75ec559b0ae09d` |

## 刷新到上游最新

```powershell
./scripts/update-deps.ps1            # 两个依赖都取上游 HEAD
./scripts/update-deps.ps1 -CommonSha <sha> -HtmlViewerSha <sha>
```
