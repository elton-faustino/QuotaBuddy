$ErrorActionPreference = 'Stop'
$buddyAppPath = Join-Path $env:LOCALAPPDATA 'QuotaBuddy\app'
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'location.json')) {
    $buddyAppPath = (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'location.json') | ConvertFrom-Json).appDirectory
}
& node (Join-Path $buddyAppPath 'integrate.cjs') --remove
if ($LASTEXITCODE -ne 0) { throw 'Não foi possível remover a integração.' }
Remove-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'QuotaBuddy' -ErrorAction SilentlyContinue
Write-Output 'Integração e inicialização automática removidas. Feche o widget pelo botão X.'
