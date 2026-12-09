# 获取 pdfium 原生库（PDF 渲染依赖）。优先从本机 QuickLook.PDFViewer 复制，否则从 pdfium-binaries 下载。
# 产物：deps/pdfium/pdfium.dll（不入库，已加入 .gitignore）
param(
    [string]$QuickLookDir = 'D:\PortableApps\QuickLook',
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'deps\pdfium')
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $OutDir 'pdfium.dll'
if (Test-Path $target) {
    Write-Host ("pdfium already present: " + $target)
    exit 0
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$candidates = @(
    (Join-Path $QuickLookDir 'UserData\QuickLook.Plugin\QuickLook.Plugin.PDFViewer\x64\pdfium.dll'),
    (Join-Path $QuickLookDir 'QuickLook.Plugin\QuickLook.Plugin.PDFViewer\x64\pdfium.dll'),
    (Join-Path $QuickLookDir 'QuickLook.Plugin\QuickLook.Plugin.PDFViewer\pdfium.dll')
)
foreach ($c in $candidates) {
    if (Test-Path $c) {
        Copy-Item $c $target -Force
        Write-Host ("copied pdfium from " + $c)
        exit 0
    }
}

# 兜底：从 pdfium-binaries 下载（BSD-3-Clause）
$url = 'https://github.com/bblanchon/pdfium-binaries/releases/latest/download/pdfium-win-x64.tgz'
$tgz = Join-Path $env:TEMP 'pdfium-win-x64.tgz'
Write-Host ("downloading " + $url)
Invoke-WebRequest -Uri $url -OutFile $tgz -UseBasicParsing
$extract = Join-Path $env:TEMP 'pdfium-extract'
Remove-Item -Recurse -Force $extract -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $extract | Out-Null
& "$env:SystemRoot\System32\tar.exe" -xzf $tgz -C $extract
$dll = Get-ChildItem $extract -Recurse -Filter 'pdfium.dll' | Select-Object -First 1
if (-not $dll) { throw 'pdfium.dll not found in downloaded archive' }
Copy-Item $dll.FullName $target -Force
Write-Host ("downloaded pdfium -> " + $target)
