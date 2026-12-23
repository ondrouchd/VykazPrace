$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'vykaz-prace-api' 'VykazPrace.Api.sln'
$api = Join-Path $root 'vykaz-prace-api' 'src' 'VykazPrace.Api'
$results = Join-Path $root 'End2EndTesting' 'runtime' 'dotnet-results'
Push-Location $root
try {
    Write-Output 'BACKEND: restore, xUnit/Moq, PostgreSQL integration and PDF verification.'
    dotnet test $solution --configuration Release --nologo --logger trx --results-directory $results
    if ($LASTEXITCODE -ne 0) { throw 'Backend verification failed.' }
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'EF tooling restore failed.' }
    dotnet ef migrations has-pending-model-changes --project $api --configuration Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Database model has changes without a migration.' }
    Write-Output 'PASS: backend and schema.'
} finally { Pop-Location }
