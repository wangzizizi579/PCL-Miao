<#
.SYNOPSIS
  Spread liquid-glass-kit into a DSH workspace so sessions there can use the skill.

.DESCRIPTION
  1. SKILL.md -> <Workspace>\.dsh\skills\liquid-glass-ui\SKILL.md
  2. install.ps1 / use-in.ps1 / README.md / vendor / templates -> <Workspace>\liquid-glass-kit\
  3. Prints how to use it from that workspace.

.PARAMETER Workspace
  Workspace root (the folder a session opens as its working directory).

.PARAMETER ProjectDir
  Optional: also install into this project right away.

.EXAMPLE
  .\use-in.ps1 -Workspace C:\code\my-workspace
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$Workspace,
  [string]$ProjectDir
)

$ErrorActionPreference = 'Stop'
$KIT = $PSScriptRoot

function Say-Step($m) { Write-Host "[..] $m" -ForegroundColor Cyan }
function Say-Ok($m)   { Write-Host "[ok] $m" -ForegroundColor Green }
function Say-Fail($m) { Write-Host "[xx] $m" -ForegroundColor Red; exit 1 }

if (-not (Test-Path -LiteralPath $Workspace)) { Say-Fail "No such workspace: $Workspace" }
$ws = (Resolve-Path -LiteralPath $Workspace).Path

# --- 1. The skill ----------------------------------------------------------
$skillDir = Join-Path $ws '.dsh\skills\liquid-glass-ui'
New-Item -ItemType Directory -Force -Path $skillDir | Out-Null
Copy-Item -LiteralPath (Join-Path $KIT 'SKILL.md') -Destination $skillDir -Force
Say-Ok "skill: $skillDir\SKILL.md"

# --- 2. The kit itself -----------------------------------------------------
$destKit = Join-Path $ws 'liquid-glass-kit'
if ($destKit -ne $KIT) {
  New-Item -ItemType Directory -Force -Path $destKit | Out-Null
  foreach ($item in 'install.ps1', 'use-in.ps1', 'README.md', 'SKILL.md') {
    $p = Join-Path $KIT $item
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $destKit -Force }
  }
  foreach ($dir in 'vendor', 'templates') {
    $p = Join-Path $KIT $dir
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $destKit -Recurse -Force }
  }
  Say-Ok "installer and offline copy: $destKit"
}
else {
  Say-Ok "kit already in the workspace: $destKit"
}

# --- 3. Optional: install into a project now ------------------------------
if ($ProjectDir) {
  $installer = Join-Path $destKit 'install.ps1'
  if (-not (Test-Path -LiteralPath $installer)) { $installer = Join-Path $KIT 'install.ps1' }
  Say-Step "install into project: $ProjectDir"
  & powershell -ExecutionPolicy Bypass -File $installer -ProjectDir $ProjectDir
  exit $LASTEXITCODE
}

Write-Host ''
Say-Ok 'ready'
Write-Host '  open a new session in that workspace and type / to see /liquid-glass-ui' -ForegroundColor Gray
Write-Host '  install into a project:' -ForegroundColor Gray
Write-Host ('   powershell -ExecutionPolicy Bypass -File "' + $destKit + '\install.ps1" -ProjectDir <project root>') -ForegroundColor Gray
