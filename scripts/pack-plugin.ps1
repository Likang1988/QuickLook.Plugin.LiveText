<#
.SYNOPSIS
  Assemble plugin build outputs, or (with -Install) replace the plugin folder of a local
  QuickLook installation and restart the host. All output messages are ASCII on purpose
  so console decodings cannot corrupt them.
.EXAMPLE
  ./scripts/pack-plugin.ps1                       # Release pack only
  ./scripts/pack-plugin.ps1 -Install -Restart   # replace <QuickLook>\QuickLook.Plugin\QuickLook.Plugin.ImageViewer
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [string]$OutDir,
    [switch]$Install,
    [string]$QuickLookDir = 'D:\PortableApps\QuickLook',
    [switch]$Restart
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot

# 各工程输出目录：本插件走 build/（QLBuildOutput）；deps 里两个上游工程保留上游相对布局，落在 deps/Build/。
$map = [ordered]@{
    "QuickLook.Common"             = "deps\Build\{0}"
    "QuickLook.Plugin.HtmlViewer"  = "deps\Build\{0}\QuickLook.Plugin\QuickLook.Plugin.HtmlViewer"
    "QuickLook.Plugin.ImageViewer" = "build\{0}\QuickLook.Plugin\QuickLook.Plugin.ImageViewer"
}
foreach ($n in $map.Keys) {
    $p = Join-Path $repo ($map[$n] -f $Configuration)
    if (-not (Test-Path (Join-Path $p "$n.dll"))) {
        throw ("missing output of " + $n + " under " + $p + "; build the solution first")
    }
}

$pkg = if ($OutDir) { $OutDir } else { Join-Path $repo "dist\QuickLook.Plugin.ImageViewer" }
Remove-Item -Recurse -Force $pkg -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $pkg | Out-Null
foreach ($n in $map.Keys) {
    Copy-Item -Recurse -Force -Path (Join-Path (Join-Path $repo ($map[$n] -f $Configuration)) "*") -Destination $pkg
}
Remove-Item -Force (Join-Path $pkg "*.pdb") -ErrorAction SilentlyContinue

$dll = Get-Item (Join-Path $pkg "QuickLook.Plugin.ImageViewer.dll")
Write-Host ("packed: " + $pkg)
Write-Host ("  files=" + (Get-ChildItem -Recurse $pkg).Count + "  entry=" + [int]($dll.Length / 1KB) + "KB  modified=" + $dll.LastWriteTime.ToString("s"))

if (-not $Install) {
    Write-Host "pack only; pass -Install to replace a QuickLook plugin folder"
    exit 0
}

# --- install ---
if (-not (Test-Path (Join-Path $QuickLookDir "QuickLook.exe"))) {
    throw ("QuickLook.exe not found under " + $QuickLookDir)
}
$dstRoot = Join-Path $QuickLookDir "QuickLook.Plugin"
$dst = Join-Path $dstRoot "QuickLook.Plugin.ImageViewer"
New-Item -ItemType Directory -Force -Path $dstRoot | Out-Null

# 宿主进程持有插件程序集句柄，先停再换文件
$proc = Get-Process QuickLook -ErrorAction SilentlyContinue
$beforePid = if ($proc) { ($proc | ForEach-Object { $_.Id }) -join "," } else { "-" }
Write-Host ("host before: pid=" + $beforePid)
$hostPath = Join-Path $QuickLookDir "QuickLook.exe"
if ($Restart -and $proc) {
    $proc | Stop-Process -Force
    Start-Sleep -Seconds 2
}

if (Test-Path $dst) {
    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $bak = "$dst.bak-$stamp"
    Rename-Item -Path $dst -NewName (Split-Path -Leaf $bak)
    Write-Host ("backup renamed -> " + $bak)
}
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Recurse -Force -Path (Join-Path $pkg "*") -Destination $dst
# 宿主自带 QuickLook.Common.dll（QuickLook 安装根目录），插件目录带一份只会引入版本分歧
Remove-Item -Force (Join-Path $dst "QuickLook.Common.dll") -ErrorAction SilentlyContinue

# 清掉宿主为旧插件做的影子副本，防止新加载吃旧缓存
$shadowRoot = Join-Path $QuickLookDir "UserData\QuickLook.Plugin"
if (Test-Path $shadowRoot) {
    Get-ChildItem $shadowRoot -Directory | Where-Object { $_.Name -like "*ImageViewer*" } | ForEach-Object {
        Remove-Item -Recurse -Force $_.FullName -ErrorAction SilentlyContinue
        Write-Host ("shadow removed: " + $_.Name)
    }
}

$new = Get-Item (Join-Path $dst "QuickLook.Plugin.ImageViewer.dll")
Write-Host ("deployed: " + $dst)
Write-Host ("  dll: " + $new.Length + " bytes  " + $new.LastWriteTime.ToString("s"))

if ($Restart) {
    Start-Process -FilePath $hostPath -WorkingDirectory $QuickLookDir
    Start-Sleep -Seconds 4
    $alive = Get-Process QuickLook -ErrorAction SilentlyContinue
    if ($alive) { Write-Host ("host restarted: pid=" + ($alive.Id -join ",")) }
    else { Write-Host "host NOT running after restart" }
} else {
    Write-Host "restart QuickLook (quit from tray, start again) to load the new plugin"
}
