$ErrorActionPreference = 'Stop'
$directory = Join-Path $env:LOCALAPPDATA 'ItqanEvaluatorBackend'
$destination = Join-Path $directory 'gemini-key.dpapi'
$secret = Read-Host 'Enter Gemini API key for this Windows user' -AsSecureString
if ($secret.Length -eq 0) { throw 'No credential was entered.' }
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$secret | ConvertFrom-SecureString | Set-Content -LiteralPath $destination
$secret.Dispose()
Write-Output 'Encrypted Gemini credential saved for this Windows user.'
