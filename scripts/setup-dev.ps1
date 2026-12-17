<#
.SYNOPSIS
  One-time local setup. Generates a random database password, writes it to .env (git-ignored)
  for Docker Compose, and stores the API connection string in .NET user-secrets (outside the repo).
  No secret is ever committed. Safe to re-run: an existing .env is reused.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$envFile = Join-Path $root '.env'

if (-not (Test-Path $envFile)) {
    $bytes = New-Object byte[] 24
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $password = [Convert]::ToBase64String($bytes) -replace '[+/=]', ''
    $lines = @('POSTGRES_USER=vault', "POSTGRES_PASSWORD=$password", 'POSTGRES_DB=vault', 'POSTGRES_PORT=5433')
    # WriteAllLines writes UTF-8 without a BOM, which Docker Compose requires.
    [System.IO.File]::WriteAllLines($envFile, $lines)
    Write-Host 'Created .env with a random password.'
}
else {
    Write-Host 'Reusing existing .env.'
}

$settings = @{}
Get-Content $envFile | Where-Object { $_ -match '^\s*([^#=]+)=(.*)$' } | ForEach-Object {
    $settings[$Matches[1].Trim()] = $Matches[2].Trim()
}

$port = if ($settings.POSTGRES_PORT) { $settings.POSTGRES_PORT } else { '5433' }
$connection = "Host=localhost;Port=$port;Database=$($settings.POSTGRES_DB);Username=$($settings.POSTGRES_USER);Password=$($settings.POSTGRES_PASSWORD)"
dotnet user-secrets set 'ConnectionStrings:Vault' $connection --project (Join-Path $root 'src/Vault.Api') | Out-Null
Write-Host 'Stored the connection string in user-secrets.'

# JWT signing key: 64 random bytes. Generated once; re-running keeps it so existing tokens stay valid.
$apiProject = Join-Path $root 'src/Vault.Api'
$existing = dotnet user-secrets list --project $apiProject
if (-not ($existing -match '^Jwt:SigningKey')) {
    $keyBytes = New-Object byte[] 64
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($keyBytes)
    dotnet user-secrets set 'Jwt:SigningKey' ([Convert]::ToBase64String($keyBytes)) --project $apiProject | Out-Null
    Write-Host 'Generated a JWT signing key in user-secrets.'
}

dotnet tool restore | Out-Null
Write-Host "Done. Next: 'docker compose up -d' then 'dotnet run --project src/Vault.Api'."
