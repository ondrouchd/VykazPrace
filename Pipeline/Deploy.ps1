[CmdletBinding()]
param([string]$EnvFile = (Join-Path $HOME '.config' 'vykazprace' 'production.env'))

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath $EnvFile -PathType Leaf)) { throw "Production configuration not found: $EnvFile" }
$compose = @('--env-file', $EnvFile, '-f', (Join-Path $root 'docker-compose.yml'))
Push-Location $root
try {
    Write-Output 'DEPLOY: validate configuration (values are not printed).'
    docker compose @compose config --quiet
    if ($LASTEXITCODE -ne 0) { throw 'Production configuration is invalid.' }
    $container = docker compose @compose ps -q db
    if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect current database.' }
    if ($container) {
        $backupDir = Join-Path $HOME '.local' 'share' 'vykazprace' 'backups'
        New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
        if ($IsLinux) {
            chmod 700 $backupDir
            if ($LASTEXITCODE -ne 0) { throw 'Unable to restrict backup directory access.' }
        }
        $backup = Join-Path $backupDir "worklog-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')).dump"
        $temporary = "/tmp/vykazprace-$([Guid]::NewGuid().ToString('N')).dump"
        Write-Output 'DEPLOY: create database backup before migrations.'
        try {
            docker compose @compose exec -T db pg_dump -U worklog -d worklog -Fc -f $temporary
            if ($LASTEXITCODE -ne 0) { throw 'Pre-deployment database backup failed.' }
            docker cp "${container}:$temporary" $backup
            if ($LASTEXITCODE -ne 0 -or (Get-Item -LiteralPath $backup).Length -eq 0) { throw 'Backup copy failed.' }
            if ($IsLinux) {
                chmod 600 $backup
                if ($LASTEXITCODE -ne 0) { throw 'Unable to restrict backup file access.' }
            }
            Write-Output "DEPLOY: backup saved to $backup"
        } finally {
            docker compose @compose exec -T db rm -f -- $temporary
            if ($LASTEXITCODE -ne 0) { Write-Warning 'Temporary database backup cleanup failed.' }
        }
    }
    Write-Output 'DEPLOY: build and start services; wait for health including the database.'
    docker compose @compose up --build --quiet-build -d --wait --wait-timeout 240
    if ($LASTEXITCODE -ne 0) {
        docker compose @compose logs --tail 60 api web admin
        throw 'Deployment health check failed. Review logs; no success was reported.'
    }
    Write-Output 'PASS: deployment is healthy.'
} finally { Pop-Location }
