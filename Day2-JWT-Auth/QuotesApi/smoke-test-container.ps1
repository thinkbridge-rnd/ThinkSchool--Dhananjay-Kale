<#
.SYNOPSIS
    Smoke-tests the published QuotesApi image against a throwaway SQL Server container.
.DESCRIPTION
    Creates its own network, SQL Server and API containers, and removes them at the end. It never
    uses your configured connection string or any existing database. All secrets are random, exist
    only for this run, and are passed to Docker by variable name, not on the command line.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Day2-JWT-Auth/QuotesApi/smoke-test-container.ps1
#>
param(
    [string]$Image = 'thinkschool/quotes-api:dev',
    [string]$SqlImage = 'mcr.microsoft.com/mssql/server:2022-latest',
    [int]$StartupTimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http

$id = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$network = "quotes-smoke-$id"
$sql = "quotes-smoke-$id-sql"
$containers = New-Object System.Collections.Generic.List[string]
$http = New-Object System.Net.Http.HttpClient
$http.Timeout = [TimeSpan]::FromSeconds(20)
$script:passed = 0

function New-Secret {
    $bytes = New-Object byte[] 32
    $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
    $generator.GetBytes($bytes)
    $generator.Dispose()
    'Aa1!' + [BitConverter]::ToString($bytes).Replace('-', '')
}

function Invoke-Docker {
    $output = & docker @args
    if ($LASTEXITCODE -ne 0) { throw "docker $($args[0]) failed with exit code $LASTEXITCODE." }
    $output
}

function Assert-That([bool]$Condition, [string]$Name) {
    if (-not $Condition) { throw "FAILED: $Name" }
    $script:passed++
    Write-Host "  PASS  $Name"
}

# cmd merges the streams: Windows PowerShell 5.1 turns redirected stderr into errors.
function Get-Logs([string]$Name) { (cmd /c "docker logs $Name 2>&1") -join "`n" }

function Start-Container([string]$Name, [hashtable]$Settings, [string[]]$Options, [string]$ImageName) {
    $previous = @{}
    $arguments = @('run', '--detach', '--name', $Name, '--network', $network) + $Options
    try {
        foreach ($key in $Settings.Keys) {
            $previous[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $Settings[$key])
            $arguments += @('--env', $key)
        }
        $containers.Add($Name)
        Invoke-Docker @arguments $ImageName | Out-Null
    }
    finally {
        foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
    }
}

# Returns the base URL. The port is random and reachable from this computer only.
function Start-Api([string]$Suffix, [hashtable]$Settings) {
    $name = "quotes-smoke-$id-$Suffix"
    Start-Container $name $Settings @('--publish', '127.0.0.1::8080') $Image
    "http://$(Invoke-Docker port $name 8080/tcp | Select-Object -First 1)"
}

function Send([string]$Method, [string]$Url, $Body, [string]$Token) {
    $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]$Method), $Url
    if ($null -ne $Body) {
        $json = ConvertTo-Json $Body -Compress
        $request.Content = New-Object System.Net.Http.StringContent $json, ([Text.Encoding]::UTF8), 'application/json'
    }
    if ($Token) {
        $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $Token
    }
    $response = $http.SendAsync($request).GetAwaiter().GetResult()
    $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $json = $null
    if ($text.StartsWith('{')) { $json = ConvertFrom-Json $text }
    [pscustomobject]@{ Status = [int]$response.StatusCode; Text = $text; Json = $json }
}

function Wait-Until([string]$What, [scriptblock]$Condition) {
    $deadline = (Get-Date).AddSeconds($StartupTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 500
    }
    throw "Timed out after $StartupTimeoutSeconds seconds waiting for $What."
}

function Wait-Status([string]$Name, [string]$Url, [int]$Status) {
    Wait-Until "$Url to return $Status" {
        if ((Invoke-Docker inspect --format '{{.State.Running}}' $Name) -ne 'true') {
            throw "Container $Name stopped during startup."
        }
        try { (Send 'GET' $Url).Status -eq $Status } catch { $false } # not listening yet
    }
}

$saPassword = New-Secret
$jwtKey = New-Secret
$userPassword = New-Secret
$userEmail = "smoke-$id@example.com"
$basicHealth = '{"status":"Healthy","service":"QuotesApi"}'
$connection = "Server=$sql,1433;Database=QuotesSmoke_$id;User Id=sa;Password=$saPassword;TrustServerCertificate=True"

try {
    Write-Host "Image $Image"
    $config = Invoke-Docker image inspect --format '{{json .Config}}' $Image | ConvertFrom-Json
    $platform = Invoke-Docker image inspect --format '{{.Os}}/{{.Architecture}}' $Image
    Assert-That ($platform -eq 'linux/amd64') 'image is linux/amd64'
    Assert-That ($config.User -and $config.User -notin @('0', 'root')) "image runs as non-root user '$($config.User)'"
    Assert-That ($null -ne $config.ExposedPorts.'8080/tcp') 'image exposes port 8080'
    Assert-That (-not ($config.Env -match '^(Jwt__|ConnectionStrings__|SeedUser__)')) 'image contains no secret settings'
    $files = Invoke-Docker run --rm --entrypoint ls $Image -1 /app
    Assert-That ($files -contains 'QuotesApi.SqlServerMigrations.dll') 'image contains the migrations assembly'
    Assert-That (-not ($files -match '\.db$|sqlite')) 'image contains no SQLite files'

    Invoke-Docker network create $network | Out-Null
    Start-Container $sql @{ ACCEPT_EULA = 'Y'; MSSQL_SA_PASSWORD = $saPassword } @() $SqlImage

    # These two need no database, so they run while SQL Server starts.
    Write-Host 'Invalid configuration'
    $invalid = "quotes-smoke-$id-invalid"
    Start-Api 'invalid' @{ ConnectionStrings__Quotes = $connection } | Out-Null
    Wait-Until 'the API without Jwt:Key to stop' {
        (Invoke-Docker inspect --format '{{.State.Running}}' $invalid) -eq 'false'
    }
    Assert-That ((Invoke-Docker inspect --format '{{.State.ExitCode}}' $invalid) -ne '0') 'without Jwt:Key the API refuses to start'
    Assert-That ((Get-Logs $invalid) -match "'JwtOptions'.*The Key field is required") 'the log names the missing setting'

    Write-Host 'Database outage'
    $url = Start-Api 'outage' @{
        ConnectionStrings__Quotes          = $connection.Replace("Server=$sql,", 'Server=127.0.0.1,')
        Jwt__Key                           = $jwtKey
        Database__ApplyMigrationsOnStartup = 'false'
    }
    Wait-Status "quotes-smoke-$id-outage" "$url/health/live" 200
    Assert-That $true '/health/live is 200 without a database'
    $health = Send 'GET' "$url/health"
    Assert-That ($health.Status -eq 200 -and $health.Text -ceq $basicHealth) '/health is 200 with the expected JSON without a database'
    $ready = Send 'GET' "$url/health/ready"
    Assert-That ($ready.Status -eq 503 -and $ready.Text -eq 'Unhealthy') '/health/ready is 503 without a database'

    Write-Host 'First start: migrations and seeding (Development)'
    $env:SQLCMDPASSWORD = $saPassword
    Wait-Until 'SQL Server' {
        cmd /c "docker exec --env SQLCMDPASSWORD $sql /opt/mssql-tools18/bin/sqlcmd -C -b -l 2 -S localhost -U sa -Q ""SELECT 1"" >nul 2>&1"
        $LASTEXITCODE -eq 0
    }
    $setup = "quotes-smoke-$id-setup"
    $url = Start-Api 'setup' @{
        ASPNETCORE_ENVIRONMENT    = 'Development'
        ConnectionStrings__Quotes = $connection
        Jwt__Key                  = $jwtKey
        SeedUser__Email           = $userEmail
        SeedUser__Password        = $userPassword
    }
    Wait-Status $setup "$url/health/ready" 200
    Assert-That $true 'migrations created the schema; /health/ready is 200'
    Invoke-Docker stop --time 35 $setup | Out-Null
    Assert-That ((Invoke-Docker inspect --format '{{.State.ExitCode}}' $setup) -eq '0') 'docker stop shuts the API down cleanly'

    Write-Host 'Application (Production, startup migrations off)'
    $api = "quotes-smoke-$id-api"
    $url = Start-Api 'api' @{
        ConnectionStrings__Quotes          = $connection
        Jwt__Key                           = $jwtKey
        Database__ApplyMigrationsOnStartup = 'false'
    }
    Wait-Status $api "$url/health/ready" 200
    $health = Send 'GET' "$url/health"
    Assert-That ($health.Status -eq 200) '/health is 200 without a token'
    Assert-That ($health.Text -ceq $basicHealth) '/health returns the expected JSON'
    Assert-That ((Send 'GET' "$url/health/live").Status -eq 200) '/health/live is 200'
    Assert-That ((Send 'GET' "$url/api/quotes").Json.totalCount -eq 0) 'quotes can be listed without a token'

    $quote = @{ author = 'Smoke Test'; text = 'Containers should be boring.' }
    Assert-That ((Send 'POST' "$url/api/quotes" $quote).Status -eq 401) 'creating a quote without a token is 401'
    $badLogin = Send 'POST' "$url/api/auth/login" @{ email = $userEmail; password = 'wrong' }
    Assert-That ($badLogin.Status -eq 401) 'a wrong password is 401'

    $login = Send 'POST' "$url/api/auth/login" @{ email = $userEmail; password = $userPassword }
    Assert-That ($login.Status -eq 200 -and $login.Json.access_token) 'login returns a token'
    $token = $login.Json.access_token

    $created = Send 'POST' "$url/api/quotes" $quote $token
    Assert-That ($created.Status -eq 201) 'a quote can be created with the token'
    $quoteUrl = "$url/api/quotes/$($created.Json.id)"
    Assert-That ((Send 'GET' $quoteUrl).Json.text -eq $quote.text) 'the quote is read back from SQL Server'
    Assert-That ((Send 'GET' "$url/api/quotes").Json.totalCount -eq 1) 'the cached page is refreshed after the write'

    $refreshBody = @{ refreshToken = $login.Json.refresh_token }
    Assert-That ((Send 'POST' "$url/api/auth/refresh" $refreshBody).Status -eq 200) 'the refresh token is rotated'
    Assert-That ((Send 'POST' "$url/api/auth/refresh" $refreshBody).Status -eq 401) 'the old refresh token is rejected'

    $job = Send 'POST' "$url/api/background-jobs/quote-report" $null $token
    Assert-That ($job.Status -eq 202) 'a background job is accepted'
    Wait-Until 'the background job' { (Get-Logs $api) -match "Background job $($job.Json.jobId) .* completed" }
    Assert-That $true 'the background job completes'

    Assert-That ((Send 'DELETE' $quoteUrl $null $token).Status -eq 204) 'the quote can be deleted'
    Assert-That ((Send 'GET' $quoteUrl).Status -eq 404) 'the deleted quote is 404'

    $logs = ($containers | Where-Object { $_ -ne $sql } | ForEach-Object { Get-Logs $_ }) -join "`n"
    $leaks = @($saPassword, $jwtKey, $userPassword, $token) | Where-Object { $logs.Contains($_) }
    Assert-That (-not $leaks) 'no password, key or token appears in the API logs'

    Write-Host "`nSmoke test passed: $script:passed checks."
}
catch {
    Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red
    foreach ($name in $containers) {
        Write-Host "--- last log lines of $name"
        Write-Host (((Get-Logs $name) -split "`n" | Select-Object -Last 15) -join "`n")
    }
    exit 1
}
finally {
    $env:SQLCMDPASSWORD = $null
    $http.Dispose()
    # Only what this run created. --volumes removes the anonymous SQL Server data volume.
    foreach ($name in $containers) { cmd /c "docker rm --force --volumes $name >nul 2>&1" }
    cmd /c "docker network rm $network >nul 2>&1"
}
