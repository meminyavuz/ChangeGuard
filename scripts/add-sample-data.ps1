<#
Adds a sample shop to the local catalog, so that the web app has something to show:

    powershell -ExecutionPolicy Bypass -File scripts/add-sample-data.ps1

Asks for the sign-in of an admin and of a second user, who becomes an approver, because nobody
can approve their own change request. It can run again; what already exists is kept.
docs/demo.md shows what to try with it.
#>
param(
    [string]$Gateway = "http://localhost:5250",
    [pscredential]$Admin = (Get-Credential -Message "ChangeGuard: admin (email and password)"),
    [pscredential]$Approver = (Get-Credential -Message "ChangeGuard: second user, becomes an approver")
)

$ErrorActionPreference = "Stop"

function Send-Request([string]$Method, [string]$Path, $Body, [string]$Token) {
    $options = @{ Method = $Method; Uri = "$Gateway/api/$Path"; UseBasicParsing = $true; Headers = @{} }
    if ($Token) { $options.Headers.Authorization = "Bearer $Token" }
    if ($Body) {
        $options.ContentType = "application/json; charset=utf-8"
        $options.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Compress -Depth 10))
    }
    return Invoke-RestMethod @options
}

function Get-Token([pscredential]$Credential) {
    $login = $Credential.GetNetworkCredential()
    try {
        # The user name can look like "domain\user", so it is not taken from the split parts.
        $body = @{ email = $Credential.UserName; password = $login.Password }
        return (Send-Request "Post" "auth/login" $body).accessToken
    }
    catch {
        throw "Could not sign in as $($Credential.UserName). $($_.Exception.Message)"
    }
}

function Add-Asset([string]$Name, [string]$Type, [string]$OwnerTeam) {
    $found = Send-Request "Get" "assets?type=$Type&pageSize=100&search=$([Uri]::EscapeDataString($Name))" $null $adminToken
    $asset = $found.items | Where-Object { $_.name -eq $Name } | Select-Object -First 1
    if (-not $asset) {
        $asset = Send-Request "Post" "assets" @{ name = $Name; type = $Type; ownerTeam = $OwnerTeam } $adminToken
    }
    return $asset.id
}

function Add-Dependency([string]$User, [string]$Used) {
    Send-Request "Put" "assets/$User/dependencies/$Used" $null $adminToken | Out-Null
}

$adminToken = Get-Token $Admin
$approverToken = Get-Token $Approver

$approverId = (Send-Request "Get" "auth/me" $null $approverToken).id
Send-Request "Put" "users/$approverId/roles/Approver" $null $adminToken | Out-Null

# Three teams are affected: high risk, needs two approvals.
$stockTable = Add-Asset "Stok tablosu" "Table" "Depo"
$stockService = Add-Asset "Stok servisi" "Service" "Depo"
$cartService = Add-Asset "Sepet servisi" "Service" "Satış"
$orderService = Add-Asset "Sipariş servisi" "Service" "Satış"
$cargoService = Add-Asset "Kargo servisi" "Service" "Lojistik"
Add-Dependency $stockService $stockTable
Add-Dependency $cartService $stockService
Add-Dependency $orderService $stockService
Add-Dependency $cargoService $orderService

# One team is affected: medium risk, needs one approval.
$invoiceTable = Add-Asset "Fatura tablosu" "Table" "Finans"
$invoiceReport = Add-Asset "Fatura raporu" "Report" "Finans"
Add-Dependency $invoiceReport $invoiceTable

# The database "magaza", as docs/import.md imports one: tables with columns, and who uses which column.
function New-Table([string]$Name, [string]$OwnerTeam, [string[]]$Columns, [string]$Type = "Table") {
    $list = @($Columns | ForEach-Object { $column, $dataType = $_ -split ":"; @{ name = $column; dataType = $dataType } })
    return @{ schema = "public"; name = $Name; type = $Type; ownerTeam = $OwnerTeam; columns = $list }
}

function New-Usage([string]$User, [string]$Table, [string[]]$Columns, [bool]$Unknown = $false) {
    return @{ user = $User; schema = "public"; name = $Table; columns = @($Columns); unknown = $Unknown }
}

function New-Link([string]$From, [string]$To, [string[]]$Columns) {
    return @{ schema = "public"; name = $From; usesSchema = "public"; usesName = $To; columns = @($Columns) }
}

Send-Request "Post" "schema-imports" @{
    database  = "magaza"
    relations = @(
        (New-Table "Customers" "Müşteri" @("Id:uuid", "Name:text", "Email:text", "Phone:text", "Fax:text")),
        (New-Table "Orders" "Satış" @("Id:uuid", "CustomerId:uuid", "Total:numeric(10,2)", "Note:text")),
        (New-Table "customer_invoices" "Finans" @("Email:text", "Total:numeric(10,2)") "View")
    )
    usages    = @(
        (New-Link "Orders" "Customers" @("Id")),
        (New-Link "customer_invoices" "Customers" @("Id", "Email")),
        (New-Link "customer_invoices" "Orders" @("CustomerId", "Total"))
    )
} $adminToken | Out-Null

$campaignService = Add-Asset "Kampanya servisi" "Service" "Pazarlama"
$supportPanel = Add-Asset "Destek paneli" "Application" "Destek"
Send-Request "Post" "usage-imports" @{
    database = "magaza"
    since    = [DateTime]::UtcNow.AddDays(-30).ToString("o")
    takenAt  = [DateTime]::UtcNow.AddDays(-3).ToString("o")
    usages   = @(
        (New-Usage "order_service" "Customers" @("Id", "Email")),
        (New-Usage "order_service" "Orders" @("Id", "CustomerId", "Total")),
        (New-Usage "campaign_service" "Customers" @("Id", "Name", "Phone")),
        # Like "SELECT * FROM Orders": nobody knows which columns it needs.
        (New-Usage "support_panel" "Orders" @("Id") $true)
    )
    users    = @(
        @{ name = "order_service"; assetId = $orderService },
        @{ name = "campaign_service"; assetId = $campaignService },
        @{ name = "support_panel"; assetId = $supportPanel }
    )
} $adminToken | Out-Null

$mobileApp = Add-Asset "Mobil uygulama" "Application" "Mobil"
$invoiceView = Add-Asset "magaza.customer_invoices" "View" "Finans"
Add-Dependency $mobileApp $orderService
Add-Dependency $invoiceReport $invoiceView

Write-Host "Done. $($Approver.UserName) is an approver now; sign in again to use it. What to try: docs/demo.md"
