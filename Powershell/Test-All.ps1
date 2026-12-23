$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    & (Join-Path $root 'Pipeline' 'Test-Backend.ps1')
    & (Join-Path $root 'Pipeline' 'Test-Client.ps1')
    & (Join-Path $root 'Pipeline' 'Test-End2End.ps1')
    Write-Output 'PASS: All verification stages completed.'
} finally { Pop-Location }
