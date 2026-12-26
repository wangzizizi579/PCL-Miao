<#
.SYNOPSIS
  Install Liquid Glass UI into any React project (React 19 + Tailwind CSS v4).

.DESCRIPTION
  Default: install through the shadcn CLI (needs network).
  -Offline: copy the 38 component files from this package's vendor\ directory instead.
  Then it handles three things that otherwise break the build:
  the @ui-sdk dependencies, tsconfig target ES2022, and an eslint ignore for the folder.

.PARAMETER ProjectDir
  Target project root (the directory holding package.json).

.PARAMETER Offline
  Do not touch the registry; copy vendor\liquid-glass.

.PARAMETER Force
  Overwrite an existing components\liquid-glass.

.PARAMETER NoDeps
  Skip npm dependency installation (@ui-sdk/core, @ui-sdk/react).

.EXAMPLE
  .\install.ps1 -ProjectDir C:\code\my-app
.EXAMPLE
  .\install.ps1 -ProjectDir C:\code\my-app -Offline
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$ProjectDir,
  [switch]$Offline,
  [switch]$Force,
  [switch]$NoDeps
)

$ErrorActionPreference = 'Stop'
$KIT = $PSScriptRoot
$REG = 'https://liquidglass.onemorethink.dev/r/liquid-glass.json'
$CLI = 'shadcn@4.24.1'
$NL = [Environment]::NewLine

function Say-Step($m) { Write-Host "[..] $m" -ForegroundColor Cyan }
function Say-Ok($m)   { Write-Host "[ok] $m" -ForegroundColor Green }
function Say-Warn($m) { Write-Host "[!!] $m" -ForegroundColor Yellow }
function Say-Fail($m) { Write-Host "[xx] $m" -ForegroundColor Red; exit 1 }

# Native tools (npx/npm) write their progress to stderr. Under
# $ErrorActionPreference = 'Stop' PowerShell 5.1 turns that into a terminating
# error, so relax it for the duration of the call and keep only the exit code.
function Invoke-Native([string]$Exe, [string[]]$Arguments) {
  $prev = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try {
    & $Exe @Arguments 2>&1 | Out-Null
    return $LASTEXITCODE
  }
  finally { $ErrorActionPreference = $prev }
}

# --- 0. Target project -----------------------------------------------------
if (-not (Test-Path -LiteralPath $ProjectDir)) { Say-Fail "No such directory: $ProjectDir" }
$root = (Resolve-Path -LiteralPath $ProjectDir).Path
$pkgPath = Join-Path $root 'package.json'
if (-not (Test-Path -LiteralPath $pkgPath)) {
  Say-Fail "No package.json in $root - pass the project root (the folder holding package.json)"
}
$pkg = Get-Content -LiteralPath $pkgPath -Raw | ConvertFrom-Json
Say-Step "project: $root"

$deps = @{}
foreach ($scope in 'dependencies', 'devDependencies') {
  if ($pkg.PSObject.Properties.Name -contains $scope -and $pkg.$scope) {
    foreach ($d in $pkg.$scope.PSObject.Properties) { $deps[$d.Name] = [string]$d.Value }
  }
}

# --- 1. Preflight ----------------------------------------------------------
if (-not $deps.ContainsKey('tailwindcss')) { Say-Warn 'no tailwindcss in package.json: this kit needs Tailwind CSS v4' }
elseif ($deps['tailwindcss'] -match 'v?3\.') { Say-Warn "tailwindcss $($deps['tailwindcss']): the kit needs v4" }
if ($deps.ContainsKey('react') -and $deps['react'] -notmatch '^[\^~>=v ]*19') {
  Say-Warn "react $($deps['react']): the kit needs React 19"
}

$hasSrc   = Test-Path -LiteralPath (Join-Path $root 'src')
$compRoot = if ($hasSrc) { Join-Path $root 'src\components' } else { Join-Path $root 'components' }
$glassDir = Join-Path $compRoot 'liquid-glass'
$relComp  = ($compRoot.Substring($root.Length).TrimStart('\') -replace '\\', '/')

# --- 2. Component files ----------------------------------------------------
$present = Test-Path -LiteralPath (Join-Path $glassDir 'glass-action-button.tsx')

if ($present -and -not $Force) {
  Say-Ok "$relComp/liquid-glass already there (add -Force to overwrite)"
}
elseif ($Offline) {
  $src = Join-Path $KIT 'vendor\liquid-glass'
  if (-not (Test-Path -LiteralPath $src)) { Say-Fail "Offline copy missing: $src" }
  Say-Step "copy offline copy -> $relComp/liquid-glass"
  New-Item -ItemType Directory -Force -Path $compRoot | Out-Null
  Copy-Item -LiteralPath $src -Destination $compRoot -Recurse -Force
  Say-Ok 'copied offline (no network)'
}
else {
  Push-Location $root
  try {
    if (-not (Test-Path -LiteralPath (Join-Path $root 'components.json'))) {
      Say-Step 'shadcn init (radix + nova preset)'
      $initCode = Invoke-Native 'npx' @('--yes', $CLI, 'init', '-y', '-b', 'radix', '-p', 'nova')
      if ($initCode -ne 0) { Say-Warn 'shadcn init did not finish cleanly; trying the components anyway' }
    }
    Say-Step 'shadcn add liquid-glass'
    $code = Invoke-Native 'npx' @('--yes', $CLI, 'add', $REG, '-y')
  }
  finally { Pop-Location }

  if ($code -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $glassDir 'glass-action-button.tsx'))) {
    Say-Warn 'CLI install failed; falling back to the offline copy'
    $src = Join-Path $KIT 'vendor\liquid-glass'
    if (-not (Test-Path -LiteralPath $src)) { Say-Fail 'online install failed and there is no offline copy; check the network and retry' }
    New-Item -ItemType Directory -Force -Path $compRoot | Out-Null
    Copy-Item -LiteralPath $src -Destination $compRoot -Recurse -Force
    Say-Ok 'copied from the offline copy'
  }
  else { Say-Ok 'CLI install finished' }
}

# --- 3. Dependencies: the components' behaviour comes from @ui-sdk ----------
if ($deps.ContainsKey('@ui-sdk/core') -and $deps.ContainsKey('@ui-sdk/react')) {
  Say-Ok '@ui-sdk/core and @ui-sdk/react already in package.json'
}
elseif ($NoDeps) {
  Say-Warn '-NoDeps given: without @ui-sdk/core and @ui-sdk/react importing liquid-glass fails to build'
}
else {
  Say-Step 'install @ui-sdk/core and @ui-sdk/react'
  Push-Location $root
  try { $depCode = Invoke-Native 'npm' @('install', '@ui-sdk/core', '@ui-sdk/react') }
  finally { Pop-Location }
  if ($depCode -ne 0) { Say-Warn 'dependency install failed; run later: npm i @ui-sdk/core @ui-sdk/react' }
  else { Say-Ok 'dependencies installed' }
}

# --- 4. tsconfig: target must be >= ES2022 (the engine uses a /.../s regex) -
$tsFiles = @((Join-Path $root 'tsconfig.json'), (Join-Path $root 'src\tsconfig.json')) |
  Where-Object { Test-Path -LiteralPath $_ }
if (-not $tsFiles) {
  Say-Warn 'no tsconfig.json found; skipping the target change'
}
foreach ($file in $tsFiles) {
  try { $j = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json } catch { Say-Warn "cannot parse $file"; continue }
  if (-not ($j.PSObject.Properties.Name -contains 'compilerOptions')) {
    $j | Add-Member -NotePropertyName compilerOptions -NotePropertyValue ([pscustomobject]@{})
  }
  $cur = $j.compilerOptions.target
  if ($cur -and $cur -match '^(ES20(2[2-9]|[3-9]\d)|ESNext|esnext)$') { Say-Ok "tsconfig target already $cur"; continue }
  $j.compilerOptions | Add-Member -NotePropertyName target -NotePropertyValue 'ES2022' -Force
  $j | ConvertTo-Json -Depth 32 | Set-Content -LiteralPath $file -Encoding utf8
  Say-Ok "tsconfig target: $cur -> ES2022"
}

# --- 5. eslint: keep the vendored files verbatim, lint past them ------------
$eslintCfg = @((Join-Path $root 'eslint.config.mjs'), (Join-Path $root 'eslint.config.js')) |
  Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $eslintCfg) {
  Say-Warn 'no eslint.config.mjs: if next build later reports lint errors in liquid-glass, add that folder to ignores'
}
else {
  $text = Get-Content -LiteralPath $eslintCfg -Raw
  if ($text -match 'liquid-glass') {
    Say-Ok 'eslint already ignores liquid-glass'
  }
  elseif ($text -match 'ignores\s*:\s*\[') {
    $entry = '"' + $relComp + '/liquid-glass/**",'
    $re = New-Object regex('(ignores\s*:\s*\[)')
    $text = $re.Replace($text, ('$1' + $NL + '      ' + $entry), 1)
    Set-Content -LiteralPath $eslintCfg -Value $text -Encoding utf8
    Say-Ok "eslint now ignores $relComp/liquid-glass/**"
  }
  else {
    Say-Warn 'eslint config has no ignores array; left untouched'
  }
}

# --- 6. Next steps ---------------------------------------------------------
$spec = $relComp -replace '^src/', ''
$import = '@/components/liquid-glass'
if ($spec -ne 'components') { $import = '@/' + $spec + '/liquid-glass' }

Write-Host ''
Say-Ok 'done'
Write-Host "  import { GlassActionButton } from '$import'" -ForegroundColor Gray
Write-Host '  template: templates\deploy-button.tsx (Deploy -> Deploying... -> Deployed)' -ForegroundColor Gray
Write-Host '  rules: one GlassActionButton per screen; on a flat panel use material="tinted" with a bg-* class' -ForegroundColor Gray
