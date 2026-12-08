<#
.SYNOPSIS
  刷新 deps/ 里的两个上游依赖到指定提交（默认各自 HEAD），并把出处写回 deps/README.md
#>
[CmdletBinding()]
param(
    [string]$CommonSha,
    [string]$HtmlViewerSha,
    [string]$Proxy
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$bt = [string][char]96

function Get-Head([string]$api) {
    (Invoke-RestMethod -Uri $api -Headers @{ "User-Agent" = "quicklook-live-text" }).sha
}

function Invoke-Native([string]$file, [string[]]$cmdArgs) {
    & $file @cmdArgs
    if ($LASTEXITCODE) { throw ("{0} 执行失败" -f $file) }
}

if (-not $CommonSha)     { $CommonSha     = Get-Head "https://api.github.com/repos/QL-Win/QuickLook.Common/commits/HEAD" }
if (-not $HtmlViewerSha) { $HtmlViewerSha = Get-Head "https://api.github.com/repos/QL-Win/QuickLook/commits/HEAD" }

$curlArgs = @("-sSL")
if ($Proxy) { $curlArgs = @("--proxy", $Proxy) + $curlArgs }

# 1) QuickLook.Common：独立仓库，整包替换
$tmp = Join-Path $env:TEMP ("ql-deps-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
Invoke-Native "curl.exe" ($curlArgs + @("-o", (Join-Path $tmp "common.tgz"), ("https://codeload.github.com/QL-Win/QuickLook.Common/tar.gz/{0}" -f $CommonSha)))
Invoke-Native "tar.exe" @("-xzf", (Join-Path $tmp "common.tgz"), "-C", $tmp, "--strip-components=1")
$dst = Join-Path $repo "deps\QuickLook.Common"
Remove-Item -Recurse -Force $dst
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Recurse -Force (Join-Path $tmp "*") $dst
Remove-Item -Recurse -Force $tmp

# 2) QuickLook.Plugin.HtmlViewer：主仓子目录，稀疏克隆后整包替换
$dstHv = Join-Path $repo "deps\QuickLook.Plugin\QuickLook.Plugin.HtmlViewer"
$clone = Join-Path $env:TEMP ("qlhv-" + [guid]::NewGuid().ToString("N"))
$gitArgs = @("clone", "--quiet", "--depth", "1", "--filter=blob:none", "--sparse")
if ($Proxy) { $gitArgs += @("-c", ("http.proxy={0}" -f $Proxy)) }
Invoke-Native "git.exe" ($gitArgs + @("https://github.com/QL-Win/QuickLook.git", $clone))
Push-Location $clone
try { Invoke-Native "git.exe" @("sparse-checkout", "set", "QuickLook.Plugin/QuickLook.Plugin.HtmlViewer") }
finally { Pop-Location }
Remove-Item -Recurse -Force $dstHv
New-Item -ItemType Directory -Force -Path $dstHv | Out-Null
Copy-Item -Recurse -Force (Join-Path $clone "QuickLook.Plugin\QuickLook.Plugin.HtmlViewer\*") $dstHv
Remove-Item -Recurse -Force $clone

# 3) 出处写回 deps/README.md 的两行表格
$readme = Join-Path $repo "deps\README.md"
$lines = Get-Content -Encoding UTF8 $readme
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match 'QuickLook\.Common\s*\|') {
        $lines[$i] = "| QuickLook.Common | https://github.com/QL-Win/QuickLook.Common | " + $bt + $CommonSha + $bt + " |"
    }
    if ($lines[$i] -match 'HtmlViewer\s*\|') {
        $lines[$i] = "| QuickLook.Plugin.HtmlViewer | https://github.com/QL-Win/QuickLook | " + $bt + $HtmlViewerSha + $bt + " |"
    }
}
Set-Content -Path $readme -Value $lines -Encoding UTF8
Write-Host ("deps refreshed: Common=" + $CommonSha.Substring(0,7) + " HtmlViewer=" + $HtmlViewerSha.Substring(0,7))
