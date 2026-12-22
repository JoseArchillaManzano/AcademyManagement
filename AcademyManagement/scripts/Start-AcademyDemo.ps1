[CmdletBinding()]
param(
    [ValidatePattern('^[a-zA-Z0-9_]+_demo$')]
    [string]$Database = 'academy_demo',
    [ValidateRange(1, 65535)]
    [int]$Port = 5432,
    [string]$DatabaseUser = 'postgres',
    [securestring]$DatabasePassword,
    [string]$OwnerEmail = 'propietario@example.invalid',
    [securestring]$OwnerPassword,
    [switch]$PrepareOnly
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/Academy.Web/Academy.Web.csproj'

if ($null -eq $DatabasePassword) {
    $DatabasePassword = Read-Host "Contraseña PostgreSQL para $DatabaseUser" -AsSecureString
}
if ($DatabasePassword.Length -eq 0) {
    throw "La contraseña de PostgreSQL para $DatabaseUser está vacía. Escribe la contraseña del rol al primer aviso."
}
if ($null -eq $OwnerPassword) {
    $OwnerPassword = Read-Host 'Contraseña del propietario demo (mayúscula, minúscula, cifra y símbolo)' -AsSecureString
}

$connection = [System.Data.Common.DbConnectionStringBuilder]::new()
$connection['Host'] = '127.0.0.1'
$connection['Port'] = $Port
$connection['Database'] = $Database
$connection['Username'] = $DatabaseUser
$connection['Password'] = [pscredential]::new($DatabaseUser, $DatabasePassword).GetNetworkCredential().Password
$ownerSecret = [pscredential]::new($OwnerEmail, $OwnerPassword)
$settings = @{
    'ConnectionStrings__Academy' = $connection.ConnectionString
    'ASPNETCORE_ENVIRONMENT' = 'Development'
    'DOTNET_ENVIRONMENT' = 'Development'
    'SessionAutomation__Enabled' = 'false'
    'Bootstrap__Password' = $ownerSecret.GetNetworkCredential().Password
}

$previous = @{}
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
    }

    dotnet build -c Release $project
    if ($LASTEXITCODE) { throw 'Falló la compilación Release.' }
    dotnet run -c Release --no-build --no-launch-profile --project $project -- migrate
    if ($LASTEXITCODE) { throw "Falló la migración. Comprueba PostgreSQL y el acceso a la base $Database." }
    dotnet run -c Release --no-build --no-launch-profile --project $project -- seed-demo $OwnerEmail
    if ($LASTEXITCODE) { throw 'Falló la preparación de datos de demostración.' }

    [Environment]::SetEnvironmentVariable('Bootstrap__Password', $null, 'Process')
    if (-not $PrepareOnly) {
        Write-Host "Abre http://localhost:5258 e inicia sesión con $OwnerEmail en demo-local."
        dotnet run -c Release --no-build --no-launch-profile --project $project --urls http://localhost:5258
        if ($LASTEXITCODE) { throw 'Falló el arranque de AcademyManagement.' }
    }
}
finally {
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
}
