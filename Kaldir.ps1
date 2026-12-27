$name = 'Ekran S' + [char]0x00FC + 'resi'
Get-Process EkranSuresi -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'EkranSuresi' -ErrorAction SilentlyContinue
foreach ($dir in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $dir ($name + '.lnk'))
}
Start-Sleep -Milliseconds 500
Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $env:LOCALAPPDATA 'EkranSuresi\program')
Write-Host 'Program kaldirildi. Kayitli sureler %LOCALAPPDATA%\EkranSuresi\veri klasorunde duruyor.'
