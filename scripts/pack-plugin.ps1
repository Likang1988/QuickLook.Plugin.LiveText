<#
.SYNOPSIS
  Assemble plugin build outputs, or (with -Install) replace the plugin folder of a local
  QuickLook installation and restart the host.
.NOTES
  QuickLook 会把 QuickLook.Plugin 下的每个子目录当插件扫描，因此：
  1) 备份必须放到插件扫描根之外（否则同名程序集被多路径加载，WPF 会报"资源不可用"）；
  2) 插件目录里不能出现嵌套的 QuickLook.Plugin 子目录（deps 构建产物会带一个）。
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
# deps/Build 里带一个 QuickLook.Plugin 子树（HtmlViewer 的原始布局），不能带进插件目录
Remove-Item -Recurse -Force (Join-Path $pkg "QuickLook.Plugin") -ErrorAction SilentlyContinue

$dll = Get-Item (Join-Path $pkg "QuickLook.Plugin.ImageViewer.dll")
Write-Host ("packed: " + $pkg)
Write-Host ("  files=" + (Get-ChildItem -Recurse $pkg).Count + "  entry=" + [int]($dll.Length / 1KB) + "KB  modified=" + $dll.LastWriteTime.ToString("s"))

if (-not $Install) {
    Write-Host "pack only; pass -Install to replace a QuickLook plugin folder"
    exit 0
}

if (-not (Test-Path (Join-Path $QuickLookDir "QuickLook.exe"))) { throw ("QuickLook.exe not found under " + $QuickLookDir) }
$dstRoot = Join-Path $QuickLookDir "QuickLook.Plugin"
$dst = Join-Path $dstRoot "QuickLook.Plugin.ImageViewer"
$backupRoot = Join-Path $QuickLookDir "_plugin-backups"
New-Item -ItemType Directory -Force -Path $dstRoot, $backupRoot | Out-Null

# 清掉历史上误放在扫描根里的备份目录（会与主插件同名程序集冲突）
Get-ChildItem $dstRoot -Directory -Filter "QuickLook.Plugin.ImageViewer.bak-*" -ErrorAction SilentlyContinue | ForEach-Object {
    Move-Item $_.FullName (Join-Path $backupRoot $_.Name) -Force
    Write-Host ("migrated legacy backup: " + $_.Name)
}

$proc = Get-Process QuickLook -ErrorAction SilentlyContinue
Write-Host ("host before: pid=" + (($proc | ForEach-Object { $_.Id }) -join ","))
$hostPath = Join-Path $QuickLookDir "QuickLook.exe"
if ($Restart -and $proc) { $proc | Stop-Process -Force; Start-Sleep -Seconds 2 }

if (Test-Path $dst) {
    $bak = Join-Path $backupRoot ("QuickLook.Plugin.ImageViewer.bak-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
    Move-Item $dst $bak -Force
    Write-Host ("backup moved -> " + $bak)
}
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Recurse -Force -Path (Join-Path $pkg "*") -Destination $dst
Remove-Item -Force (Join-Path $dst "QuickLook.Common.dll") -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force (Join-Path $dst "QuickLook.Plugin") -ErrorAction SilentlyContinue

$shadowRoot = Join-Path $QuickLookDir "UserData\QuickLook.Plugin"
if (Test-Path $shadowRoot) {
    Get-ChildItem $shadowRoot -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*ImageViewer*" } | ForEach-Object {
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
    if ($alive) { Write-Host ("host restarted: pid=" + ($alive.Id -join ",")) } else { Write-Host "host NOT running after restart" }
} else {
    Write-Host "restart QuickLook (quit from tray, start again) to load the new plugin"
}
