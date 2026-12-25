# Builds the floating player window with the compiler included in Windows and
# tells Chrome that this extension may start it. Nothing is downloaded and no
# administrator rights are needed. Run uninstall.cmd to undo it.
$ErrorActionPreference = 'Stop'
$name = 'com.ytmusic.miniplayer'
$extension = Split-Path $PSScriptRoot -Parent
$bin = Join-Path $PSScriptRoot 'bin'
$exe = Join-Path $bin 'MiniPlayer.exe'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'

New-Item -ItemType Directory -Force $bin | Out-Null
Get-Process MiniPlayer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
$references = 'System.dll', 'System.Core.dll', 'System.Web.Extensions.dll', 'System.Xaml.dll',
  'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll' |
  ForEach-Object { '/reference:' + (Join-Path $framework $_) }
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /optimize+ "/out:$exe" $references (Join-Path $PSScriptRoot 'MiniPlayer.cs')
if ($LASTEXITCODE -ne 0) { throw 'Could not build the player window.' }

# Chrome derives the ID of an unpacked extension from its folder path.
$path = $extension.Substring(0, 1).ToUpper() + $extension.Substring(1)
$hash = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::Unicode.GetBytes($path))
$id = -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })

$manifest = Join-Path $bin "$name.json"
$json = @{
  name = $name
  description = 'YT Music Mini Player window'
  path = $exe
  type = 'stdio'
  allowed_origins = @("chrome-extension://$id/")
} | ConvertTo-Json
[IO.File]::WriteAllText($manifest, $json)

$key = "HKCU:\Software\Google\Chrome\NativeMessagingHosts\$name"
New-Item -Path $key -Force | Out-Null
Set-Item -Path $key -Value $manifest
Write-Host "Done. The floating player is ready for extension $id."
