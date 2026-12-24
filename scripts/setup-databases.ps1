<#
Prepares the local databases and the message broker. Run it once at the start and after every new migration,
while the services are stopped:

    powershell -ExecutionPolicy Bypass -File scripts/setup-databases.ps1

- Applies the migrations as the PostgreSQL admin.
- Gives every service its own role, which can only use the tables of its own database.
  The Audit Service can add and read entries, but not change or delete them.
- Creates the queues, and gives every service its own RabbitMQ user, which can only send
  its own events or read its own queue. See messaging/definitions.json.
- Creates new passwords for these roles and users on every run and stores them in user-secrets
  and, for the containers, in the .secrets folder, which Git ignores.
#>
param(
    [string]$EnvFile = ".env",
    [int]$Port = 5432
)

$ErrorActionPreference = "Stop"
Set-Location (Split-Path $PSScriptRoot)

$all = "SELECT, INSERT, UPDATE, DELETE"
$services = @(
    @{ Name = "Identity"; Database = "changeguard_identity"; Role = "identity_service"; Privileges = $all }
    @{ Name = "Catalog"; Database = "changeguard_catalog"; Role = "catalog_service"; Privileges = $all }
    @{ Name = "ChangeRequest"; Database = "changeguard_change_requests"; Role = "change_request_service"; Privileges = $all }
    @{ Name = "Approval"; Database = "changeguard_approvals"; Role = "approval_service"; Privileges = $all }
    @{ Name = "Notification"; Database = "changeguard_notifications"; Role = "notification_service"; Privileges = $all }
    @{ Name = "Audit"; Database = "changeguard_audit"; Role = "audit_service"; Privileges = "SELECT, INSERT" }
)

function Assert-Success([string]$Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step failed." }
}

function Read-EnvValue([string]$Name) {
    $line = Get-Content $EnvFile | Where-Object { $_ -like "$Name=*" } | Select-Object -Last 1
    if (-not $line) { throw "$Name is missing in $EnvFile." }
    return $line.Substring($Name.Length + 1).Trim()
}

function New-Password {
    $bytes = New-Object byte[] 24
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    $random.GetBytes($bytes)
    $random.Dispose()
    return -join ($bytes | ForEach-Object { $_.ToString("x2") })
}

function Set-Secret([string]$Project, [string]$Name, [string]$Value) {
    dotnet user-secrets set $Name $Value --project $Project | Out-Null
    Assert-Success "Saving the secret $Name"
}

# The SQL goes through standard input, so passwords do not appear in the list of processes.
function Invoke-Sql([string]$Database, [string]$Sql, [string[]]$Variables = @()) {
    $options = $Variables | ForEach-Object { "-v"; $_ }
    $Sql | docker compose exec -T postgres psql -U changeguard -d $Database -q -v ON_ERROR_STOP=1 $options
    Assert-Success "SQL on $Database"
}

$adminPassword = (Read-EnvValue "POSTGRES_PASSWORD") -replace "'", "''"
$grants = Get-Content "database/grant-service.sql" -Raw
$broker = Get-Content "messaging/definitions.json" -Raw | ConvertFrom-Json
$brokerUsers = @()

docker compose up -d --wait
Assert-Success "docker compose up"
dotnet tool restore | Out-Null
Assert-Success "dotnet tool restore"
dotnet build --verbosity quiet
Assert-Success "dotnet build"

New-Item ".secrets" -ItemType Directory -Force | Out-Null

foreach ($service in $services) {
    $project = "src/Services/$($service.Name)Service"
    $role = $service.Role
    $password = New-Password
    $brokerPassword = New-Password
    # The service has the same name in PostgreSQL and in RabbitMQ.
    $brokerUsers += @{ name = $role; password = $brokerPassword; tags = "" }
    $address = "Host=localhost;Port=$Port;Database=$($service.Database)"

    Set-Secret $project "RabbitMq:Password" $brokerPassword
    Set-Secret $project "ConnectionStrings:$($service.Name)Db" "$address;Username=$role;Password=$password"

    # Containers reach the database under another address than "dotnet run" does.
    $variables = @(
        "ConnectionStrings__$($service.Name)Db=Host=postgres;Database=$($service.Database);Username=$role;Password=$password"
        "RabbitMq__Password=$brokerPassword"
    )
    Set-Content ".secrets/$($service.Name.ToLowerInvariant()).env" $variables -Encoding Ascii

    dotnet ef database update --no-build --project $project --connection "$address;Username=changeguard;Password='$adminPassword'" | Out-Null
    Assert-Success "The migration of $($service.Name)"

    Invoke-Sql $service.Database @"
SELECT 'CREATE ROLE $role' WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '$role') \gexec
ALTER ROLE $role LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '$password';
"@
    Invoke-Sql $service.Database $grants @(
        "database=$($service.Database)", "role=$role", "privileges=$($service.Privileges)")

    Write-Host "$($service.Name): ready"
}

# Like the SQL, this goes through standard input. With "-q", rabbitmqctl cannot read it.
$broker | Add-Member "users" $brokerUsers
$broker | ConvertTo-Json -Depth 10 -Compress | docker compose exec -T rabbitmq rabbitmqctl import_definitions | Out-Null
Assert-Success "Preparing RabbitMQ"
Write-Host "RabbitMQ: ready"

Write-Host "Done."
