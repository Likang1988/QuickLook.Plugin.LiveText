<#
.SYNOPSIS
  暂停 / 恢复 QuickLook 插件（不改配置，靠文件名让宿主不再加载）。
.DESCRIPTION
  QuickLook 的 PluginManager 会在两个扫描根里递归找 "QuickLook.Plugin.*.dll"：
    便携版用户插件目录: QuickLook\UserData\QuickLook.Plugin
    内置插件目录:       QuickLook\QuickLook.Plugin
  本脚本把目标插件的 DLL 重命名为 *.dll.off（不再匹配 *.dll）来暂停，改回来即恢复。
  改动需完全退出 QuickLook（托盘退出）再启动才生效；-Restart 可自动完成。
.EXAMPLE
  ./scripts/plugin-toggle.ps1 -Name LiveText -Disable -Restart
  ./scripts/plugin-toggle.ps1 -Name PDFViewer -Enable -Restart
  ./scripts/plugin-toggle.ps1 -Status
#>
[CmdletBinding()]
param(
    [string]$Name,
    [switch]$Disable,
    [switch]$Enable,
    [switch]$Status,
    [string]$QuickLookDir = 'D:\PortableApps\QuickLook',
    [switch]$Restart
)

$ErrorActionPreference = 'Stop'
$suffix = '.dll.off'
$roots = @(
    (Join-Path $QuickLookDir 'UserData\QuickLook.Plugin'),
    (Join-Path $QuickLookDir 'QuickLook.Plugin')
)

function Get-PluginDlls([string]$filter) {
    $result = @()
    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }
        foreach ($dll in Get-ChildItem $root -Recurse -File -Filter 'QuickLook.Plugin.*.dll' -ErrorAction SilentlyContinue) {
            if (-not $filter -or $dll.Name -like "*$filter*") {
                $result += [pscustomobject]@{ File = $dll; Enabled = $true }
            }
        }
        foreach ($dll in Get-ChildItem $root -Recurse -File -Filter 'QuickLook.Plugin.*.dll.off' -ErrorAction SilentlyContinue) {
            if (-not $filter -or $dll.Name -like "*$filter*") {
                $result += [pscustomobject]@{ File = $dll; Enabled = $false }
            }
        }
    }
    return $result
}

if ($Status -or -not $Name) {
    $items = Get-PluginDlls $null | Sort-Object { $_.File.Name }
    foreach ($i in $items) {
        $state = if ($i.Enabled) { '启用' } else { '暂停' }
        Write-Host ($state.PadRight(4) + '  ' + $i.File.Name)
    }
    exit 0
}

$targets = @(Get-PluginDlls $Name)
if ($targets.Count -eq 0) { throw ("没有找到名称包含 '" + $Name + "' 的插件 DLL；用 -Status 查看") }
if (-not $Disable -and -not $Enable) { throw '请指定 -Disable 或 -Enable（或 -Status）' }

$changed = 0
foreach ($t in $targets) {
    $file = $t.File
    if ($Disable -and $t.Enabled) {
        Move-Item $file.FullName ($file.FullName + $suffix) -Force
        Write-Host ('已暂停: ' + $file.Name)
        $changed++
    }
    elseif ($Enable -and -not $t.Enabled) {
        $restored = $file.FullName.Substring(0, $file.FullName.Length - $suffix.Length)
        Move-Item $file.FullName $restored -Force
        Write-Host ('已恢复: ' + (Split-Path $restored -Leaf))
        $changed++
    }
}
if ($changed -eq 0) { Write-Host ('没有变化（' + $Name + ' 已是目标状态）') }

$proc = Get-Process QuickLook -ErrorAction SilentlyContinue
if ($Restart) {
    if ($proc) { $proc | Stop-Process -Force; Start-Sleep -Seconds 2 }
    Start-Process -FilePath (Join-Path $QuickLookDir 'QuickLook.exe') -WorkingDirectory $QuickLookDir
    Start-Sleep -Seconds 4
    $alive = Get-Process QuickLook -ErrorAction SilentlyContinue
    if ($alive) { Write-Host ('宿主已重启: pid=' + ($alive.Id -join ',')) } else { Write-Host '宿主未启动' }
} elseif ($changed -gt 0) {
    Write-Host '改动需完全退出 QuickLook（托盘退出）再启动才生效；加 -Restart 可自动完成'
}
