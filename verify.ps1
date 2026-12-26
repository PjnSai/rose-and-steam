# Runs every check, on a PC and in CI. Before the first run: npm ci --prefix web
# CI runs the two parts side by side. The checks on the whole repository go with
# staff, the quicker part.
param([ValidateSet('all', 'web', 'staff')][string]$Part = 'all')

$ErrorActionPreference = 'Stop'
$OutputEncoding = [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
$env:ASTRO_TELEMETRY_DISABLED = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

$root = $PSScriptRoot
$web = Join-Path $root 'web'
$staff = Join-Path $root 'staff'
$failed = @()
$times = @()

function Invoke-Check([string]$name, [scriptblock]$check) {
  Write-Host "`n== $name"
  $watch = [Diagnostics.Stopwatch]::StartNew()
  $why = $null
  try {
    $global:LASTEXITCODE = 0
    & $check
    if ($LASTEXITCODE -ne 0) { throw "exit code $LASTEXITCODE" }
  }
  catch { $why = "$_" }
  $seconds = [int]$watch.Elapsed.TotalSeconds
  # So that CI shows where the time goes
  $script:times += "{0,5} s  {1}" -f $seconds, $name
  if ($null -eq $why) { Write-Host "passed: $name ($seconds s)" }
  else {
    Write-Host "FAILED: $name ($why) ($seconds s)"
    $script:failed += $name
  }
}

# gitleaks can only scan a folder, so copy what Git would commit into one
function Find-SecretsInFiles {
  $copy = Join-Path ([IO.Path]::GetTempPath()) "secret-scan-$([guid]::NewGuid())"
  try {
    foreach ($file in git -c core.quotePath=false ls-files --cached --others --exclude-standard) {
      if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { continue }
      $target = Join-Path $copy $file
      [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
      Copy-Item -LiteralPath $file -Destination $target
    }
    gitleaks dir $copy --no-banner --redact --verbose
  }
  finally {
    if (Test-Path -LiteralPath $copy) { Remove-Item -LiteralPath $copy -Recurse -Force }
  }
}

# Every path staged or ever committed, checked against every ignore rule. That
# covers secret files (.gitignore) and private files (.git/info/exclude).
function Find-ForbiddenFiles {
  if ((git rev-parse --is-shallow-repository) -ne 'false') { throw 'full history is needed' }

  $exclude = git rev-parse --git-path info/exclude
  if (-not (Test-Path -LiteralPath $exclude) -or @(Get-Content -LiteralPath $exclude) -cnotcontains '*.md') {
    throw "the private-file rules are missing from $exclude"
  }

  $staged = @(git -c core.quotePath=false ls-files)
  if ($LASTEXITCODE -ne 0) { throw 'could not list files' }
  $past = @(git -c core.quotePath=false log --all -m --no-renames --name-only --format=)
  if ($LASTEXITCODE -ne 0) { throw 'could not read history' }
  $paths = $staged + $past | Where-Object { $_ } | Sort-Object -Unique

  # NUL separators, because Windows line endings would break the matching
  $output = (($paths -join "`0") + "`0") | git check-ignore --no-index --stdin -z
  # 0 means something matched, 1 means nothing did
  if ($LASTEXITCODE -gt 1) { throw 'git check-ignore failed' }
  $global:LASTEXITCODE = 0

  $found = @(($output -join "`n") -split "`0" | Where-Object { $_.Trim() })
  if ($found) {
    $found | ForEach-Object { Write-Host "  $_" }
    throw 'these files must not be in the repository or its history'
  }
}

function Test-Web {
  Invoke-Check 'Format' { npm run --silent format:check }
  Invoke-Check 'Lint' { npm run --silent lint }
  Invoke-Check 'Types' { npm run --silent types }
  Invoke-Check 'Tests' { npm run --silent test }
  Invoke-Check 'Build' { npm run --silent build }
  # Builds again and starts its own server. A missing browser is a failure.
  Invoke-Check 'Browser checks' { npm run --silent test:browser }
  # Only after the browser checks have ended, which would slow the pages being timed
  Invoke-Check 'Speed checks' { npm run --silent test:speed }
  Invoke-Check 'Dependency audit' { npm audit --audit-level=low }
}

function Test-Staff {
  # Vulnerable packages are left to the last check, so they don't fail the rest
  Invoke-Check 'Staff packages match the lock files' { dotnet restore --locked-mode -p:NuGetAudit=false }
  Invoke-Check 'Staff tools' { dotnet tool restore }
  Invoke-Check 'Staff format' { dotnet format --verify-no-changes --no-restore }
  Invoke-Check 'Staff build' { dotnet build --no-restore }
  Invoke-Check 'Staff tests' { dotnet test --no-build }
  # --force, so an unchanged restore still asks again. Any known vulnerability
  # is an error, and so is not being able to ask.
  Invoke-Check 'Staff dependency audit' { dotnet restore --locked-mode --force }
}

function Test-Repository {
  Invoke-Check 'Secrets in history' { gitleaks git . --no-banner --redact --verbose }
  Invoke-Check 'Secrets in staged changes' { gitleaks git . --staged --no-banner --redact --verbose }
  Invoke-Check 'Secrets in files' { Find-SecretsInFiles }
  Invoke-Check 'Private and secret files' { Find-ForbiddenFiles }
}

if ($Part -ne 'staff') {
  if (-not (Test-Path (Join-Path $web 'node_modules'))) {
    Write-Host 'Packages are missing. Run: npm ci --prefix web'
    exit 1
  }
  Push-Location $web
  try { Test-Web } finally { Pop-Location }
}
if ($Part -ne 'web') {
  Push-Location $staff
  try { Test-Staff } finally { Pop-Location }
  Push-Location $root
  try { Test-Repository } finally { Pop-Location }
}

Write-Host "`nSeconds taken:"
$times | ForEach-Object { Write-Host $_ }

if ($failed) {
  Write-Host "`nFailed: $($failed -join ', ')"
  exit 1
}
Write-Host "`nAll checks passed."
