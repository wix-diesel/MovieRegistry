#Requires -Version 7.3
[CmdletBinding(PositionalBinding = $false)]
param(
  [string]$EnvironmentDirectory = (Join-Path $PSScriptRoot '../.env'),
  [Parameter(Position = 0)][string]$CollectorEnvFile,
  [Parameter(Position = 1)][string]$RegisterEnvFile,
  [Parameter(Position = 2)][string]$UserManagerEnvFile,
  [Parameter(Position = 3)][string]$UiEnvFile,
  [Parameter(Position = 4)][string]$FirebaseAdminCredentialFile,
  [switch]$WithoutImport,
  [ValidateSet('Up', 'Down', 'Validate')][string]$Action = 'Up'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$environment = (Resolve-Path -LiteralPath $EnvironmentDirectory).Path
$composeEnv = (Resolve-Path -LiteralPath (Join-Path $environment 'compose.env')).Path

function Get-Settings([string]$Path) {
  $settings = @{}
  foreach ($line in Get-Content -LiteralPath $Path) {
    if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$') {
      $settings[$Matches[1]] = $Matches[2].Trim('"', "'")
    }
  }
  return $settings
}

function Resolve-Input([string]$Path, [string]$DefaultName) {
  if (-not $Path) { $Path = Join-Path $environment $DefaultName }
  return (Resolve-Path -LiteralPath $Path).Path
}

$settings = Get-Settings $composeEnv
$ui = Get-Settings (Resolve-Input $UiEnvFile 'ui.env')
$project = if ($settings['PROJECT_NAME']) { $settings['PROJECT_NAME'] } else { 'movieregistry-local' }
$variables = @{
  MOVIEREGISTRY_COLLECTOR_ENV = Resolve-Input $CollectorEnvFile 'collector.env'
  MOVIEREGISTRY_REGISTER_ENV = Resolve-Input $RegisterEnvFile 'register.env'
  MOVIEREGISTRY_USERMANAGER_ENV = Resolve-Input $UserManagerEnvFile 'usermanager.env'
  MOVIEREGISTRY_FIREBASE_CREDENTIAL = Resolve-Input $FirebaseAdminCredentialFile 'firebase-admin.json'
  MOVIEREGISTRY_COSMOS_CERTIFICATE = Join-Path $environment 'cosmos-emulator.pem'
  MOVIEREGISTRY_IMPORT_ENABLED = if ($WithoutImport) { 'false' } else { 'true' }
}
if ($project -ne 'movieregistry-local') {
  foreach ($service in @('redis', 'usermanager', 'collector', 'register', 'ui')) {
    $variables["MOVIEREGISTRY_$($service.ToUpperInvariant())_CONTAINER"] = "$project-$service"
  }
}
foreach ($name in @('PROJECT_ID', 'API_KEY', 'APP_ID', 'AUTH_DOMAIN')) {
  $value = $ui["VITE_FIREBASE_$name"]
  if ([string]::IsNullOrWhiteSpace($value)) { throw "UI の設定に VITE_FIREBASE_$name がありません。" }
  $composeName = if ($name -eq 'PROJECT_ID') { 'PROJECT' } else { $name }
  $variables["MOVIEREGISTRY_FIREBASE_$composeName"] = $value
}

$previous = @{}
try {
  foreach ($entry in $variables.GetEnumerator()) {
    $previous[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, 'Process')
    [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
  }
  $composeArgs = @('compose', '--project-name', $project, '--env-file', $composeEnv, '-f', (Join-Path $PSScriptRoot 'compose.local-firebase.yml'))
  if ($Action -eq 'Validate') {
    docker @composeArgs config --quiet
  }
  elseif ($Action -eq 'Down') {
    docker @composeArgs down
  }
  else {
    docker @composeArgs config --quiet
    docker build -f (Join-Path $PSScriptRoot 'CatalogService/CatalogServce.API/Dockerfile') -t moviecollector:local-firebase $root
    docker build -f (Join-Path $PSScriptRoot 'ImportService/MovieRegistry.Import.API/Dockerfile') -t movieregister:local-firebase $root
    docker build -f (Join-Path $PSScriptRoot 'UserManager/UserManager.API/Dockerfile') -t usermanager:local-firebase $root
    docker build -f (Join-Path $PSScriptRoot 'Web/MovieRegistry.Web/Dockerfile.dev') -t moviecollector-ui:local-firebase (Join-Path $PSScriptRoot 'Web/MovieRegistry.Web')
    docker @composeArgs up -d --wait --wait-timeout 150 usermanager-cosmos
    $certificate = docker @composeArgs exec -T usermanager-cosmos bash -o pipefail -c 'openssl s_client -connect localhost:8081 -servername localhost </dev/null 2>/dev/null | openssl x509'
    $certificate | Set-Content -LiteralPath $variables['MOVIEREGISTRY_COSMOS_CERTIFICATE'] -Encoding ascii
    docker @composeArgs run --rm --no-deps usermanager initialize-cosmos-emulator
    docker @composeArgs up -d
  }
}
finally {
  foreach ($entry in $previous.GetEnumerator()) {
    [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
  }
}
