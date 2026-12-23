$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = "vykazprace-smoke-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$compose = @('-f', (Join-Path $root 'docker-compose.yml'),
    '-f', (Join-Path $root 'Docker' 'docker-compose.smoke.yml'), '-p', $project)
$keys = @('DB_PASSWORD', 'ADMIN_USERNAME', 'ADMIN_PASSWORD', 'LAN_IP', 'APP_HOST', 'ADMIN_HOST', 'APP_NETWORK_CIDR',
    'COMPANY_NAME', 'SMOKE_ADMIN_USERNAME', 'SMOKE_ADMIN_PASSWORD', 'PLAYWRIGHT_BASE_URL', 'PLAYWRIGHT_ADMIN_URL',
    'SMOKE_WORKER_PORT', 'SMOKE_ADMIN_PORT')
$saved = @{}
foreach ($key in $keys) { $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }

function Assert-NativeSuccess([string]$step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed (exit $LASTEXITCODE)." }
}

try {
    $env:DB_PASSWORD = [Guid]::NewGuid().ToString('N')
    $env:ADMIN_USERNAME = 'smoke-admin'
    $env:ADMIN_PASSWORD = [Guid]::NewGuid().ToString('N')
    $env:SMOKE_ADMIN_USERNAME = $env:ADMIN_USERNAME
    $env:SMOKE_ADMIN_PASSWORD = $env:ADMIN_PASSWORD
    $env:LAN_IP = '127.0.0.1'
    $env:APP_HOST = 'localhost'
    $env:ADMIN_HOST = '127.0.0.1'
    $env:APP_NETWORK_CIDR = '172.29.171.0/24'
    $env:COMPANY_NAME = 'Česká testovací firma'
    if (-not $env:SMOKE_WORKER_PORT) { $env:SMOKE_WORKER_PORT = '18443' }
    if (-not $env:SMOKE_ADMIN_PORT) { $env:SMOKE_ADMIN_PORT = '19443' }
    $env:PLAYWRIGHT_BASE_URL = "https://localhost:$($env:SMOKE_WORKER_PORT)"
    $env:PLAYWRIGHT_ADMIN_URL = "https://127.0.0.1:$($env:SMOKE_ADMIN_PORT)"
    docker compose @compose config --quiet
    Assert-NativeSuccess 'Compose validation'
    docker compose @compose up --build --quiet-build -d --wait --wait-timeout 60
    if ($LASTEXITCODE -ne 0) {
        docker compose @compose logs --tail 60 web admin api
        $webContainer = docker compose @compose ps -q web
        if ($webContainer) { docker inspect $webContainer --format '{{json .State.Health}}' }
        throw 'Docker startup or health check failed.'
    }
    Assert-NativeSuccess 'Docker startup'
    $images = docker compose @compose images -q
    Assert-NativeSuccess 'Test image inspection'
    foreach ($image in ($images | Select-Object -Unique)) {
        docker image inspect $image --format 'Test image {{.Id}}: {{.Os}}/{{.Architecture}}'
        Assert-NativeSuccess 'Test image architecture'
    }
    Push-Location $PSScriptRoot
    try {
        npm test
        Assert-NativeSuccess 'Browser tests'
    } finally { Pop-Location }
    Write-Output 'PASS: Complete Docker HTTPS end-to-end scenario.'
} finally {
    $runtime = Join-Path $PSScriptRoot 'runtime'
    New-Item -ItemType Directory -Force -Path $runtime | Out-Null
    docker compose @compose logs --no-color --tail 500 |
        Set-Content -LiteralPath (Join-Path $runtime 'server.log') -Encoding utf8
    docker compose @compose down --volumes --remove-orphans --rmi local
    if ($LASTEXITCODE -ne 0) { Write-Warning "Cleanup failed for isolated test project $project." }
    foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
}
