<#
.SYNOPSIS
  把构建产物打包成 QuickLook 可双击安装的 .qlplugin。
.DESCRIPTION
  .qlplugin 就是 ZIP，结构（见宿主 QuickLook.Plugin.PluginInstaller）：
    - 根目录必须有 QuickLook.Plugin.Metadata.config（Namespace 需以 QuickLook.Plugin. 开头）
    - 插件文件平铺在根目录（安装时整个解压到 UserPluginPath\<Namespace>）
  为减小体积，发布包只保留 x64 原生库（插件依赖的 pdfium / OneOCR 均只有 x64）。
.EXAMPLE
  ./scripts/pack-qlplugin.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [string]$Version = '1.0.0',
    [string]$OutDir,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$entryName = 'QuickLook.Plugin.LiveText'

if (-not $NoBuild) {
    dotnet build (Join-Path $repo "$entryName.sln") -c $Configuration -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
}

$staging = Join-Path $repo "dist\$entryName"
& (Join-Path $PSScriptRoot 'pack-plugin.ps1') -Configuration $Configuration -OutDir $staging | Out-Host

# 只保留 x64 原生库，去掉 arm64/x86 大文件
$prune = @(
    (Join-Path $staging 'Magick.Native-Q8-arm64.dll'),
    (Join-Path $staging 'Magick.Native-Q8-x86.dll'),
    (Join-Path $staging 'exiv2-ql-32.dll'),
    (Join-Path $staging 'runtimes\win-x86'),
    (Join-Path $staging 'runtimes\win-arm64')
)
foreach ($full in $prune) {
    if (Test-Path $full) { Remove-Item $full -Recurse -Force }
}

$metadata = @"
<?xml version="1.0" encoding="utf-8"?>
<Metadata>
  <Namespace>$entryName</Namespace>
  <Version>$Version</Version>
  <Description>图片与 PDF 实况文本：直接拖选图片/PDF 中的文字复制；扫描版 PDF 走 OneOCR，文本层 PDF 走 pdfium 原生文本。</Description>
</Metadata>
"@
$metaPath = Join-Path $staging 'QuickLook.Plugin.Metadata.config'
[IO.File]::WriteAllText($metaPath, $metadata, (New-Object Text.UTF8Encoding($false)))

if (-not $OutDir) { $OutDir = Join-Path $repo 'dist' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$pkg = Join-Path $OutDir "$entryName-$Version.qlplugin"
Remove-Item $pkg -Force -ErrorAction SilentlyContinue

Add-Type -AssemblyName System.IO.Compression; Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($pkg, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem $staging -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($staging.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $rel, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally { $zip.Dispose() }

$sizeMb = [math]::Round((Get-Item $pkg).Length / 1MB, 1)
Write-Host ("packed qlplugin: " + $pkg)
Write-Host ("  size=" + $sizeMb + "MB  version=" + $Version + "  files=" + (Get-ChildItem $staging -Recurse -File).Count)
