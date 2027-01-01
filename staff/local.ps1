# Runs one staff account command against the local database: ./local.ps1 add-staff
# ./local.ps1 web starts the staff app at http://127.0.0.1:5080, until Ctrl+C.
# It takes only the settings that one needs from .env and gives them to nothing else,
# so none is left in this window.
$ErrorActionPreference = 'Stop'

# Settings given this way beat every other. preferHostingUrls makes that so for the
# address too, or Kestrel's own settings could open the app to the network.
# AllowedHosts stops a website that points its own name at this computer. There is no
# proxy here, so no address header is believed. The Turnstile keys are Cloudflare's
# public test keys, which pass everyone, so they must never be used on the live site.
# A test reads this line, so keep it as one.
$webArguments = '--environment Production --urls http://127.0.0.1:5080 --preferHostingUrls true --AllowedHosts 127.0.0.1;localhost --Proxy:AddressHeader none --Turnstile:SiteKey 1x00000000000000000000AA --Turnstile:SecretKey 1x0000000000000000000000000000000AA'

function Stop-Because([string]$why) {
  [Console]::Error.WriteLine($why)
  exit 1
}

$commands = 'add-staff', 'remove-staff', 'reset-password', 'reset-2fa', 'web'
if ($args.Count -ne 1 -or $commands -cnotcontains $args[0]) {
  # Doesn't repeat what was typed, in case it was a password
  Stop-Because "Give one command and nothing else: $($commands -join ', ')"
}
$command = [string]$args[0]
$web = $command -ceq 'web'

# Before any secret is read, as the build can leave programs running
Push-Location -LiteralPath $PSScriptRoot
try { dotnet build --nologo --verbosity quiet } finally { Pop-Location }
if ($LASTEXITCODE -ne 0) { Stop-Because 'The staff app did not build.' }

$file = Join-Path (Split-Path $PSScriptRoot) '.env'
if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { Stop-Because 'There is no .env file. See .env.example.' }

function Read-Setting([string]$name) {
  $found = @([IO.File]::ReadAllLines($file) -cmatch "^\s*$name\s*=")
  if ($found.Count -ne 1) { Stop-Because "$name must be in .env once." }
  $value = $found[0].Substring($found[0].IndexOf('=') + 1).Trim()
  if ($value -eq '') { Stop-Because "$name is empty in .env." }
  # ; and quotes could add settings to the connection. Docker reads $ and # its own
  # way, so the database would have a different password.
  if ($value -match '[;"''$#]') { Stop-Because "$name in .env must not have a semicolon, quote, dollar or hash sign in it." }
  return $value
}

$port = Read-Setting 'POSTGRES_PORT'
if ($port -notmatch '^[0-9]{1,5}\z') { Stop-Because 'POSTGRES_PORT in .env must be a number.' }

# The builder quotes values, so a password can't add settings even if one got past
$connection = New-Object System.Data.Common.DbConnectionStringBuilder
$connection.Add('Host', '127.0.0.1')
$connection.Add('Port', $port)
$connection.Add('Database', 'rose_and_steam')
if ($web) {
  $connection.Add('Username', 'staff_app')
  $connection.Add('Password', (Read-Setting 'APP_PASSWORD'))
}
else {
  $connection.Add('Username', 'staff_accounts')
  $connection.Add('Password', (Read-Setting 'ACCOUNTS_PASSWORD'))
}

$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = 'dotnet'
$start.Arguments = "run --no-build --project RoseAndSteam.Staff -- $(if ($web) { $webArguments } else { $command })"
$start.WorkingDirectory = $PSScriptRoot
# With this off and nothing redirected, the command shares this window's terminal
$start.UseShellExecute = $false
$start.EnvironmentVariables["ConnectionStrings__$(if ($web) { 'App' } else { 'Accounts' })"] = $connection.ConnectionString
$start.EnvironmentVariables['TwoFactor__Key'] = Read-Setting 'TwoFactor__Key'
$start.EnvironmentVariables['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'

$process = [Diagnostics.Process]::Start($start)
$process.WaitForExit()
exit $process.ExitCode
