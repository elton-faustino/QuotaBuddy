$ErrorActionPreference = 'Stop'
$buddyDestination = Join-Path $env:LOCALAPPDATA 'QuotaBuddy\app'
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'location.json')) {
    $existingLocation = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'location.json') | ConvertFrom-Json
    if ($existingLocation.appDirectory -and (Test-Path -LiteralPath $existingLocation.appDirectory) -and (Split-Path (Split-Path $existingLocation.appDirectory) -Leaf) -eq 'QuotaBuddy') {
        $buddyDestination = $existingLocation.appDirectory
    }
}
New-Item -ItemType Directory -Force -Path $buddyDestination | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'bin\QuotaBuddy.exe') -Destination $buddyDestination -Force
if (-not ('BuddyPhysicalPath' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
public static class BuddyPhysicalPath {
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, StringBuilder p, uint length, uint flags);
 public static string Get(string path) { using(var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { var s = new StringBuilder(32768); var n=GetFinalPathNameByHandle(f.SafeFileHandle,s,(uint)s.Capacity,0); if(n==0 || n>=s.Capacity) throw new IOException("Cannot resolve physical path"); return s.ToString().StartsWith(@"\\?\") ? s.ToString().Substring(4) : s.ToString(); } }
}
'@
}
# MSIX hosts can redirect LocalAppData. Use the physical path in every entry point.
$buddyDestination = Split-Path ([BuddyPhysicalPath]::Get((Join-Path $buddyDestination 'QuotaBuddy.exe')))
$buddyDataDirectory = Split-Path $buddyDestination
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets\QuotaBuddy.ico') -Destination $buddyDestination -Force
$buddyCodex = Get-Command codex.exe -ErrorAction SilentlyContinue
$buddyCodexPath = if ($buddyCodex) { [BuddyPhysicalPath]::Get($buddyCodex.Source) } else { $null }
$buddyCodexHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
$buddyLocation = @{dataDirectory=$buddyDataDirectory;appDirectory=$buddyDestination;codexExecutable=$buddyCodexPath;codexHome=$buddyCodexHome} | ConvertTo-Json
[IO.File]::WriteAllText((Join-Path $buddyDestination 'location.json'), $buddyLocation)
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'location.json'), $buddyLocation)
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'bin\location.json'), $buddyLocation)
foreach ($buddyFile in @('capture.cjs','integrate.cjs')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $buddyFile) -Destination $buddyDestination -Force
}
& node (Join-Path $buddyDestination 'integrate.cjs')
if ($LASTEXITCODE -ne 0) { throw 'Não foi possível configurar a integração.' }
$buddyShell = New-Object -ComObject WScript.Shell
$buddyShortcut = $buddyShell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'QuotaBuddy.lnk'))
$buddyShortcut.TargetPath = Join-Path $buddyDestination 'QuotaBuddy.exe'
$buddyShortcut.WorkingDirectory = $buddyDestination
$buddyShortcut.IconLocation = (Join-Path $buddyDestination 'QuotaBuddy.ico') + ',0'
$buddyShortcut.Description = 'Saldo disponível do Claude e Codex, com média combinada'
$buddyShortcut.Save()
Start-Process -FilePath (Join-Path $buddyDestination 'QuotaBuddy.exe') -WindowStyle Hidden
Write-Output 'QuotaBuddy instalado. Atalho criado na Área de Trabalho.'
