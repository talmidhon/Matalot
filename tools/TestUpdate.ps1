# בדיקת עדכון מלאה במחשב: גרסת Debug מקוצצת כמו בהפצה, מתקין בדיקה ושרת מקומי. PowerShell 7.
# לא נוגע בתוכנה המותקנת, במשימות המתוזמנות או בהגדרות, ולא מנקה כלום.
# Work: תיקייה חדשה, שהסקריפט יוצר.
param([Parameter(Mandatory)][string]$Work, [Parameter(Mandatory)][string]$Iscc)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (Test-Path $Work) { throw 'תיקיית העבודה כבר קיימת' }
$old = "$Work\old"; $new = "$Work\new"; $web = "$Work\web"; $data = "$Work\data"; $app = "$Work\app"
$exe = "$app\Matalot.exe"; $log = "$data\app.log"; $port = 8794; $script:bad = 0
New-Item -ItemType Directory $Work, $web, $data | Out-Null

# עותק של הקוד, שבו גם גרסת Debug מתקינה עדכון. בקוד עצמו היא חסומה, ולא משנים אותו
$src = "$Work\src"; New-Item -ItemType Directory $src | Out-Null
foreach ($f in git -C $root -c core.quotepath=false ls-files) { $to = Join-Path $src $f; New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null; Copy-Item -LiteralPath (Join-Path $root $f) -Destination $to }
$hostFile = "$src\MainWindow.Host.cs"; $code = Get-Content $hostFile -Raw -Encoding utf8
$open = $code -replace '(?m)^#if DEBUG\r?\n\s*bool IShellHost\.CanInstall => false;\r?\n#endif\r?\n', ''
if ($open -eq $code) { throw 'לא נמצאה החסימה של התקנה בגרסת Debug' }
Set-Content $hostFile $open -Encoding utf8

function Publish([string]$Version, [string]$Folder) {
  dotnet publish "$src\Matalot.csproj" -c Debug -r win-x64 --self-contained "-p:Version=$Version" -o $Folder --nologo -v q | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'הבנייה נכשלה' }
}
Publish '0.9.0.1' $old
Publish '9.0.1' $new

# המתקין האמיתי, בלי הרשאות מנהל, בלי קיצורים, בלי משימות ובלי הסרה
$iss = (Get-Content "$root\installer.iss" -Raw -Encoding utf8).TrimStart([char]0xFEFF)
$iss = $iss -replace '(?m)^AppId=.*$', 'AppId=Matalot_Test' -replace '(?m)^PrivilegesRequired=\w+', "PrivilegesRequired=lowest`r`nUninstallable=no`r`nCreateUninstallRegKey=no`r`nSourceDir=$src" `
  -replace '(?m)^DefaultDirName=.*$', "DefaultDirName=$app" -replace 'OutputDir=Output', "OutputDir=$web" -replace 'Compression=lzma2', 'Compression=lzma2/fast' `
  -replace '(?ms)^\[Icons\].*?(?=^\[Code\])', "[Run]`r`nFilename: `"{app}\Matalot.exe`"; Flags: nowait; Check: Relaunch`r`n`r`n" `
  -replace 'x^', ''
if ($iss -match 'taskkill|schtasks|E9A9E980|autopf|autoprograms') { throw 'מתקין הבדיקה לא מנותק מהאמיתי' }
[IO.File]::WriteAllText("$Work\test.iss", $iss, [Text.UTF8Encoding]::new($true))
& $Iscc /Q /DAppVersion=9.0.1 "/DPublishDir=$new" "$Work\test.iss"
if ($LASTEXITCODE -ne 0) { throw 'בניית המתקין נכשלה' }
$hash = (Get-FileHash "$web\Matalot_Setup.exe").Hash
Copy-Item $old $app -Recurse

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace T -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);'
function Get-App { Get-Process Matalot -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }
function Wait-For([scriptblock]$What, [int]$Seconds) {
  $until = (Get-Date).AddSeconds($Seconds)
  do { if (& $What) { return $true }; Start-Sleep -Milliseconds 400 } while ((Get-Date) -lt $until)
  $false
}
function Check([string]$Name, $Ok) { Write-Host "$($Ok ? 'עבר ' : 'נכשל') $Name"; if (-not $Ok) { $script:bad++ } }
function Get-Version { try { (Get-Item $exe).VersionInfo.ProductVersion } catch { '' } }
function Test-Updated([int]$Before) { $now = Get-App; (Get-Version) -like '9.0.1*' -and $now -and $now.Id -ne $Before }
function Start-Old([string]$Sha, [bool]$Auto) {
  Get-App | Stop-Process -Force; Start-Sleep -Milliseconds 700
  Copy-Item "$old\*" $app -Recurse -Force
  @{ AutoUpdate = $Auto; DebugUntil = [DateTimeOffset]::Now.AddDays(6).ToString('o') } | ConvertTo-Json | Set-Content "$data\settings.json"
  @{ latest_version = '9.0.1'; download_url = "http://127.0.0.1:$port/Matalot_Setup.exe"; sha256 = $Sha; whats_new = 'x' } | ConvertTo-Json | Set-Content "$web\version.json"
  (Start-Process $exe -PassThru).Id
}
function Invoke-Update([int]$Id) {
  $window = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $Id)
  $button = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'UpdateButton')
  $script:found = $null
  $ok = Wait-For { foreach ($w in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $window)) { $script:found = $w.FindFirst('Descendants', $button) }; [bool]$script:found } 20
  if ($ok) { $script:found.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
  $ok
}

$env:KIT_TEST_DATA = $data; $env:KIT_TEST_FEED = "http://127.0.0.1:$port/version.json"
$server = Start-Process python -ArgumentList '-m', 'http.server', $port, '--bind', '127.0.0.1', '--directory', "`"$web`"" -PassThru -WindowStyle Hidden
try {
  $id = Start-Old ('A' * 64) $false
  Check 'ההצעה מופיעה' (Invoke-Update $id)
  Check 'קובץ שגוי נדחה' (Wait-For { (Test-Path $log) -and (Select-String $log -Pattern 'העדכון נכשל' -Quiet) } 20)
  Check 'הגרסה הישנה נשארת פתוחה' ((Get-App).Id -eq $id -and (Get-Version) -notlike '9.0.1*')

  $id = Start-Old $hash $false
  [void](Invoke-Update $id)
  Check 'עדכון בלחיצה מותקן ונפתח מחדש' (Wait-For { Test-Updated $id } 60)
  Check 'החלון נפתח' (Wait-For { (Get-App).MainWindowHandle -ne 0 } 15)
  Check 'ההורדה נמחקה' (Wait-For { -not (Get-ChildItem $env:TEMP -Directory -Filter 'Matalot-update-*') } 15)

  $id = Start-Old $hash $true
  [void](Wait-For { (Get-App).MainWindowHandle -ne 0 } 15)
  Start-Sleep 2
  [void][T.W]::ShowWindow((Get-App).MainWindowHandle, 6)
  Check 'עדכון אוטומטי כשהחלון לא בשימוש' (Wait-For { Test-Updated $id } 110)
  Check 'הגרסה סומנה כמי שכבר נוסתה' ((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).AutoTried -eq '9.0.1')
} finally {
  Get-App | Stop-Process -Force
  Stop-Process -Id $server.Id
}
if ($script:bad) { exit 1 }
