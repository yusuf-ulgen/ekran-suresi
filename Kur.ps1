# Ekran Suresi kurulumu
$ErrorActionPreference = 'Stop'
$src  = Split-Path -Parent $MyInvocation.MyCommand.Path
$name = 'Ekran S' + [char]0x00FC + 'resi'
Get-Process EkranSuresi -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
$dst = Join-Path $env:LOCALAPPDATA 'EkranSuresi\program'
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Force (Join-Path $src 'EkranSuresi.exe'), (Join-Path $src 'app.ico') $dst
$exe = Join-Path $dst 'EkranSuresi.exe'
Unblock-File $exe -ErrorAction SilentlyContinue
$ws = New-Object -ComObject WScript.Shell
foreach ($dir in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {
    $l = $ws.CreateShortcut((Join-Path $dir ($name + '.lnk')))
    $l.TargetPath = $exe; $l.WorkingDirectory = $dst; $l.IconLocation = "$exe,0"; $l.Description = $name
    $l.Save()
}
Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'EkranSuresi' -Value "`"$exe`" --tray"
Start-Process $exe
Write-Host ''
Write-Host 'Kurulum tamam. Masaustunde kisayol olusturuldu ve program basladi.'
Write-Host 'Chrome sekme takibi icin BENIOKU.txt dosyasindaki 3. adima bakin.'
