# PCL Miao 一键发布：上传安装包 → 自动算 SHA-256 → 写版本槽位 → 发布 config.json
# 例： .\publish.ps1 -Exe 'C:\build\PCLMiao-2.99.3.0.exe' -VersionCode 29930 -VersionName '2.99.3.0'

[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [Parameter(Mandatory = $true)][int]$VersionCode,
  [Parameter(Mandatory = $true)][string]$VersionName,
  [string]$Panel,
  [string]$User = 'admin',
  [string]$Password,
  [ValidateSet('Release', 'Snapshot', 'Debug')][string]$Type = 'Release',
  [string]$Changelog = '',
  [switch]$Mandatory
)

$ErrorActionPreference = 'Stop'

if (-not $Panel) { $Panel = $env:PCL_PANEL_URL }
if (-not $Panel) {
  throw "请用 -Panel 'http://你的面板地址:8765/' 指定面板地址，或设置环境变量 PCL_PANEL_URL"
}

if (-not (Test-Path -LiteralPath $Exe)) { throw "找不到文件：$Exe" }
if (-not $Password) {
  $sec = Read-Host -AsSecureString '后台密码'
  $Password = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
    [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
}

$root = $Panel.TrimEnd('/') + '/'
$plain = $User + ':' + $Password
$auth = @{ Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($plain)) }
$json = @{ 'Content-Type' = 'application/json; charset=utf-8' }

$fileName = [IO.Path]::GetFileName($Exe)
$size = (Get-Item -LiteralPath $Exe).Length
Write-Host ('上传 {0}（{1:N1} MB）…' -f $fileName, ($size / 1MB))

$uploadUrl = $root + 'admin/api/upload?name=' + [Uri]::EscapeDataString($fileName)
$upload = Invoke-RestMethod -Uri $uploadUrl -Method Put -Headers $auth -InFile $Exe -ContentType 'application/octet-stream'
if (-not $upload.ok) { throw "上传失败：$($upload.error)" }
Write-Host ('已上传，SHA-256 = {0}' -f $upload.Sha256)

$entry = @{
  VersionCode = $VersionCode
  VersionName = $VersionName
  FileName    = $upload.FileName
  Url         = $upload.Url
  Sha256      = $upload.Sha256
  Size        = $upload.Size
  Changelog   = $Changelog
  Mandatory   = [bool]$Mandatory
}
$payload = @{ updates = @{ $Type = $entry } } | ConvertTo-Json -Depth 6

Invoke-RestMethod -Uri ($root + 'admin/api/updates') -Method Post -Headers ($auth + $json) -Body $payload | Out-Null
Write-Host "$Type 槽位已写入"

$published = Invoke-RestMethod -Uri ($root + 'admin/api/publish') -Method Post -Headers ($auth + $json) -Body '{}'
Write-Host 'config.json 已发布：'
$published.config | ConvertTo-Json -Depth 6
