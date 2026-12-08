<#
.SYNOPSIS
  把独立模式的构建产物装配成一个可直接放进 QuickLook Plugins 目录的插件包
.EXAMPLE
  ./scripts/pack-plugin.ps1
  ./scripts/pack-plugin.ps1 -Configuration Debug
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [string]$OutDir
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot

# 各工程输出目录。本插件走 build/（由 Directory.Build.props 的 QLBuildOutput 决定）；
# deps 里两个上游工程保留上游相对布局，落在 deps/Build/。值里的 {0} 是 Configuration。
$map = [ordered]@{
    "QuickLook.Common"             = "deps\Build\{0}"
    "QuickLook.Plugin.HtmlViewer"  = "deps\Build\{0}\QuickLook.Plugin\QuickLook.Plugin.HtmlViewer"
    "QuickLook.Plugin.ImageViewer" = "build\{0}\QuickLook.Plugin\QuickLook.Plugin.ImageViewer"
}

foreach ($n in $map.Keys) {
    $p = Join-Path $repo ($map[$n] -f $Configuration)
    if (-not (Test-Path (Join-Path $p "$n.dll"))) { throw "missing $n output under $p -- build the solution first" }
}

$pkg = if ($OutDir) { $OutDir } else { Join-Path $repo "dist\QuickLook.Plugin.ImageViewer" }
Remove-Item -Recurse -Force $pkg -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $pkg | Out-Null
foreach ($n in $map.Keys) {
    Copy-Item -Recurse -Force -Path (Join-Path (Join-Path $repo ($map[$n] -f $Configuration)) "*") -Destination $pkg
}
Remove-Item -Force (Join-Path $pkg "*.pdb") -ErrorAction SilentlyContinue

$dll = Get-Item (Join-Path $pkg "QuickLook.Plugin.ImageViewer.dll")
Write-Host ("plugin pkg: {0}  files: {1}  entry: {2} KB" -f $pkg, (Get-ChildItem -Recurse $pkg).Count, [int]($dll.Length / 1KB))
Write-Host "把整个目录拷进 QuickLook 的 Plugins 目录即可实测实况文本。"
