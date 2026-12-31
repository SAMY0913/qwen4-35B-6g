param([string]$Python='python')
$ErrorActionPreference='Stop'
$Root=(Get-Item -LiteralPath "$PSScriptRoot/../..").FullName
Set-Location -LiteralPath $Root
$Stage=Join-Path $Root 'work/buildcore'
New-Item -ItemType Directory -Force -Path $Stage|Out-Null
$env:TMP=$env:TEMP=$Stage
$env:PYINSTALLER_CONFIG_DIR="$Stage/pyinstaller"
& $Python -B -m PyInstaller --noconfirm --onedir --windowed --name Qwen4-Core --icon "$Root/配置/出厂/app.ico" --distpath "$Stage/dist" --workpath "$Stage/work" --specpath "$Stage" "$PSScriptRoot/app.py" 2>"$Stage/log.txt"
if($LASTEXITCODE){throw 'build failed'}
Copy-Item "$Stage/dist/Qwen4-Core/Qwen4-Core.exe" -Destination "$Root/应用" -Force
Copy-Item "$Stage/dist/Qwen4-Core/_internal" -Destination "$Root/应用" -Recurse -Force
