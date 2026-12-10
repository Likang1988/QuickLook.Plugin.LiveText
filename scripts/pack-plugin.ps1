<#
.SYNOPSIS
  Build the LiveText plugin package, or install it into a local QuickLook.
.NOTES
  QuickLook 按 "QuickLook.Plugin.*.dll" 递归扫描插件目录，因此：
  1) 备份必须放在两个扫描根之外（否则同名程序集被多路径加载，WPF 报"资源不可用"）；
  2) 插件目录里不能有嵌套的 QuickLook.Plugin 子树（deps 构建产物会带一个）。
.EXAMPLE
  ./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [string]$OutDir,
    [switch]$Install,
    [string]$QuickLookDir = 'D:\PortableApps\QuickLook',
    [switch]$Restart,
    [switch]$AllowStale
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$entryName = "QuickLook.Plugin.LiveText"

$map = [ordered]@{
    "QuickLook.Common"            = "deps\Build\{0}"
    "QuickLook.Plugin.HtmlViewer" = "deps\Build\{0}\QuickLook.Plugin\QuickLook.Plugin.HtmlViewer"
    $entryName                    = "build\{0}\QuickLook.Plugin\QuickLook.Plugin.LiveText"
}
foreach ($n in $map.Keys) {
    $p = Join-Path $repo ($map[$n] -f $Configuration)
    if (-not (Test-Path (Join-Path $p "$n.dll"))) {
        throw ("missing output of " + $n + " under " + $p + "; build the solution first")
    }
}

# 构建产物可能是上次编译的旧版本：源码比 DLL 新就报错，避免静默部署旧版（踩过：装了个 1.0.1 当作 1.0.2）
$builtDll = Join-Path $repo (($map[$entryName] -f $Configuration) + "\" + $entryName + ".dll")
$sources = @(Get-ChildItem -Recurse -File -Path (Join-Path $repo "LiveText") -Include *.cs,*.xaml -ErrorAction SilentlyContinue)
$sources += @(Get-ChildItem -File -Path $repo -Filter *.cs)
$sources += @(Get-ChildItem -File -Path $repo -Filter *.xaml)
$sources += @(Get-ChildItem -File -Path $repo -Filter *.csproj)
$newest = $sources | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($newest -and (Test-Path $builtDll) -and ($newest.LastWriteTime -gt (Get-Item $builtDll).LastWriteTime) -and (-not $AllowStale)) {
    throw ("构建产物已过时：" + $newest.FullName + " 更新于 " + $newest.LastWriteTime.ToString("s") + "；先 dotnet build " + $entryName + ".sln -c " + $Configuration + "，或确认无误后加 -AllowStale")
}

$pkg = if ($OutDir) { $OutDir } else { Join-Path $repo "dist\$entryName" }
Remove-Item -Recurse -Force $pkg -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $pkg | Out-Null
foreach ($n in $map.Keys) {
    Copy-Item -Recurse -Force -Path (Join-Path (Join-Path $repo ($map[$n] -f $Configuration)) "*") -Destination $pkg
}
Remove-Item -Force (Join-Path $pkg "*.pdb") -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force (Join-Path $pkg "QuickLook.Plugin") -ErrorAction SilentlyContinue

$dll = Get-Item (Join-Path $pkg "$entryName.dll")
Write-Host ("packed: " + $pkg)
Write-Host ("  files=" + (Get-ChildItem -Recurse $pkg).Count + "  entry=" + [int]($dll.Length / 1KB) + "KB  modified=" + $dll.LastWriteTime.ToString("s"))

if (-not $Install) {
    Write-Host "pack only; pass -Install to replace the plugin folder in a QuickLook install"
    exit 0
}

if (-not (Test-Path (Join-Path $QuickLookDir "QuickLook.exe"))) { throw ("QuickLook.exe not found under " + $QuickLookDir) }

# 第三方插件装到"用户插件目录"，三种宿主布局：便携版 UserData、商店/新cargo 版 %APPDATA%\pooi.moe、旧非便携 %LOCALAPPDATA%
$portableUserRoot = Join-Path $QuickLookDir "UserData\QuickLook.Plugin"
$storeUserRoot = Join-Path $env:APPDATA "pooi.moe\QuickLook\QuickLook.Plugin"
$localUserRoot = Join-Path $env:LOCALAPPDATA "QuickLook\QuickLook.Plugin"
if (Test-Path (Join-Path $QuickLookDir "UserData")) { $userRoot = $portableUserRoot }
elseif (Test-Path (Join-Path $env:APPDATA "pooi.moe\QuickLook\QuickLook.Plugin")) { $userRoot = $storeUserRoot }
else { $userRoot = $localUserRoot }
Write-Host ("user plugin root: " + $userRoot)
New-Item -ItemType Directory -Force -Path $userRoot | Out-Null
$dst = Join-Path $userRoot $entryName
$backupRoot = Join-Path $QuickLookDir "_plugin-backups"
New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null

# 清掉误放在扫描根里的同名备份（含旧 ImageViewer 时代残留）
foreach ($root in @($userRoot, (Join-Path $QuickLookDir "QuickLook.Plugin"))) {
    if (-not (Test-Path $root)) { continue }
    Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match "^(QuickLook\.Plugin\.(LiveText|ImageViewer))\.bak-" } |
        ForEach-Object { Move-Item $_.FullName (Join-Path $backupRoot $_.Name) -Force; Write-Host ("migrated legacy backup: " + $_.Name) }
}

$proc = Get-Process QuickLook -ErrorAction SilentlyContinue
Write-Host ("host before: pid=" + (($proc | ForEach-Object { $_.Id }) -join ","))
if ($Restart -and $proc) { $proc | Stop-Process -Force; Start-Sleep -Seconds 2 }

if (Test-Path $dst) {
    $bak = Join-Path $backupRoot ("$entryName.bak-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
    Move-Item $dst $bak -Force
    Write-Host ("backup moved -> " + $bak)
}
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Recurse -Force -Path (Join-Path $pkg "*") -Destination $dst
Remove-Item -Force (Join-Path $dst "QuickLook.Common.dll") -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force (Join-Path $dst "QuickLook.Plugin") -ErrorAction SilentlyContinue

$new = Get-Item (Join-Path $dst "$entryName.dll")
Write-Host ("deployed: " + $dst)
Write-Host ("  dll: " + $new.Length + " bytes  " + $new.LastWriteTime.ToString("s"))

if ($Restart) {
    Start-Process -FilePath (Join-Path $QuickLookDir "QuickLook.exe") -WorkingDirectory $QuickLookDir
    Start-Sleep -Seconds 4
    $alive = Get-Process QuickLook -ErrorAction SilentlyContinue
    if ($alive) { Write-Host ("host restarted: pid=" + ($alive.Id -join ",")) } else { Write-Host "host NOT running after restart" }
} else {
    Write-Host "restart QuickLook (quit from tray, start again) to load the new plugin"
}
