$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location (Join-Path $root 'End2EndTesting')
try {
    Write-Output 'E2E: prepare browser and isolated production-like Docker stack.'
    npm ci --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'E2E dependency restore failed.' }
    npm audit --audit-level=moderate
    if ($LASTEXITCODE -ne 0) { throw 'E2E dependency audit failed.' }
    npx playwright install chromium
    if ($LASTEXITCODE -ne 0) { throw 'Browser installation failed.' }
    & (Join-Path $root 'End2EndTesting' 'Test-Worklog.ps1')
    Write-Output 'PASS: E2E.'
} finally { Pop-Location }
