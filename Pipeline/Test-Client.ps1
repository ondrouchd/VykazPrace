$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location (Join-Path $root 'vykaz-prace-client')
try {
    Write-Output 'CLIENT: locked restore, TypeScript/Vite build, Vitest and dependency audit.'
    npm ci --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'Client dependency restore failed.' }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'Client build failed.' }
    npm test
    if ($LASTEXITCODE -ne 0) { throw 'Client unit tests failed.' }
    npm audit --audit-level=moderate
    if ($LASTEXITCODE -ne 0) { throw 'Client dependency audit failed.' }
    Write-Output 'PASS: client.'
} finally { Pop-Location }
Push-Location (Join-Path $root 'vykaz-prace-admin')
try {
    Write-Output 'ADMIN: locked restore, TypeScript/Vite build and dependency audit.'
    npm ci --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'Admin dependency restore failed.' }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'Admin build failed.' }
    npm audit --audit-level=moderate
    if ($LASTEXITCODE -ne 0) { throw 'Admin dependency audit failed.' }
    Write-Output 'PASS: administration client.'
} finally { Pop-Location }
