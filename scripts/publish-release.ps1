<#
.SYNOPSIS
  在 GitHub 与 Gitea 上创建 release 并上传 .qlplugin 资产。
.DESCRIPTION
  坑位说明（务必保留）：
  1. 正文含中文时，PowerShell 5.1 的 Invoke-RestMethod 用系统 ANSI 代码页编码字符串 body，中文全变问号。必须把 JSON 转成 UTF-8 字节数组再发。
  2. Gitea 改 release 用 PATCH（POST 到 /releases/{id} 在该版本返回 405）。
  3. Windows 版 curl.exe 不认 MSYS 的 /tmp，临时文件一律写 %TEMP%。
.EXAMPLE
  $env:GHTOK='<gh token>'; $env:GTOK='<gitea token>'
  ./scripts/publish-release.ps1 -Version 1.0.2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$NotesFile,
    [string]$Asset,
    [string]$GithubRepo = 'Likang1988/QuickLook.Plugin.LiveText',
    [string]$GiteaRepo = 'likang/QuickLook.Plugin.LiveText',
    [string]$GiteaBase = 'http://192.168.31.2:30000',
    [string]$GithubProxy = 'http://127.0.0.1:7890',
    [string]$Tag
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Tag) { $Tag = 'v' + $Version }
if (-not $NotesFile) { $NotesFile = Join-Path $repo ('dist' + [IO.Path]::DirectorySeparatorChar + 'release-notes-' + $Tag + '.md') }
if (-not $Asset) { $Asset = Join-Path $repo ('dist' + [IO.Path]::DirectorySeparatorChar + 'QuickLook.Plugin.LiveText-' + $Version + '.qlplugin') }
if (-not (Test-Path $NotesFile)) { throw ('notes not found: ' + $NotesFile) }
if (-not (Test-Path $Asset)) { throw ('asset not found: ' + $Asset) }
$gh = $env:GHTOK
$gt = $env:GTOK
if (-not $gh) { throw 'env GHTOK (GitHub token) missing' }
if (-not $gt) { throw 'env GTOK (Gitea token) missing' }
$notes = [IO.File]::ReadAllText($NotesFile, [Text.Encoding]::UTF8)
$assetName = [IO.Path]::GetFileName($Asset)
function Utf8Bytes([string]$s) { return [Text.Encoding]::UTF8.GetBytes($s) }
function NonAscii([string]$s) {
    $n = 0
    foreach ($c in $s.ToCharArray()) { if ([int]$c -gt 127) { $n++ } }
    return $n
}
$ghHeaders = @{ Authorization = ('token ' + $gh); 'User-Agent' = 'dsh-agent'; Accept = 'application/vnd.github+json' }
$create = @{ tag_name = $Tag; name = $Tag; body = $notes; draft = $false; prerelease = $false } | ConvertTo-Json -Depth 5
$rel = Invoke-RestMethod -Method Post -Headers $ghHeaders -Proxy $GithubProxy -Uri ('https://api.github.com/repos/' + $GithubRepo + '/releases') -Body (Utf8Bytes $create) -ContentType 'application/json; charset=utf-8'
Write-Host ('github release ' + $rel.html_url)
$uploadUrl = ($rel.upload_url -replace '[{].*$', '') + '?name=' + [Uri]::EscapeDataString($assetName)
$a = Invoke-RestMethod -Method Post -Headers $ghHeaders -Proxy $GithubProxy -Uri $uploadUrl -ContentType 'application/octet-stream' -InFile $Asset -TimeoutSec 900
Write-Host ('github asset: ' + $a.name + ' ' + [math]::Round($a.size / 1MB, 1) + 'MB')
$back = Invoke-RestMethod -Headers $ghHeaders -Proxy $GithubProxy -Uri ('https://api.github.com/repos/' + $GithubRepo + '/releases/tags/' + $Tag)
Write-Host ('github body non-ascii chars = ' + (NonAscii $back.body))
$gHeaders = @{ Authorization = ('token ' + $gt) }
$gCreate = @{ tag_name = $Tag; name = $Tag; body = $notes; draft = $false; prerelease = $false } | ConvertTo-Json -Depth 5
$grel = Invoke-RestMethod -Method Post -Headers $gHeaders -Uri ($GiteaBase + '/api/v1/repos/' + $GiteaRepo + '/releases') -Body (Utf8Bytes $gCreate) -ContentType 'application/json; charset=utf-8'
Write-Host ('gitea release ' + $grel.html_url)
$fixBody = @{ body = $notes } | ConvertTo-Json -Depth 5
Invoke-RestMethod -Method Patch -Headers $gHeaders -Uri ($GiteaBase + '/api/v1/repos/' + $GiteaRepo + '/releases/' + $grel.id) -Body (Utf8Bytes $fixBody) -ContentType 'application/json; charset=utf-8' | Out-Null
Add-Type -AssemblyName System.Net.Http
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromMinutes(15)
$client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('token', $gt)
$mp = New-Object System.Net.Http.MultipartFormDataContent
$stream = [IO.File]::OpenRead($Asset)
try {
    $sc = New-Object System.Net.Http.StreamContent($stream)
    $sc.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue('application/octet-stream')
    $mp.Add($sc, 'attachment', $assetName)
    $assetUri = $GiteaBase + '/api/v1/repos/' + $GiteaRepo + '/releases/' + $grel.id + '/assets?name=' + [Uri]::EscapeDataString($assetName)
    $resp = $client.PostAsync($assetUri, $mp).Result
    Write-Host ('gitea asset http=' + [int]$resp.StatusCode)
} finally { $stream.Dispose() }
$gback = Invoke-RestMethod -Headers $gHeaders -Uri ($GiteaBase + '/api/v1/repos/' + $GiteaRepo + '/releases/tags/' + $Tag)
Write-Host ('gitea body non-ascii chars = ' + (NonAscii $gback.body))
