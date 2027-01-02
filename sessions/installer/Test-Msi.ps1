#requires -Version 5.1
# Use only with a trusted MSI produced by Build-Msi.ps1. This is not a sandbox.
# The fresh destination holds the extracted /a image and a local error log.
# Do not publish it. Logs may include local paths.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference='Stop'
$sourceRoot=(Get-Item -LiteralPath $Source).FullName
$msi=(Get-Item -LiteralPath $Package).FullName
$root=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination).TrimEnd('\')
if ([IO.Path]::GetExtension($msi) -ine '.msi' -or $root.Contains('"')) { throw 'Specify a local .msi file and valid output directory.' }
if (Test-Path -LiteralPath $root) { throw 'Specify a fresh directory for the administrative image.' }
$main=Join-Path $sourceRoot 'AIUsageBarSessions.exe'
$version=([version][Diagnostics.FileVersionInfo]::GetVersionInfo($main).FileVersion).ToString(3)
$installer=New-Object -ComObject WindowsInstaller.Installer
$installer.UILevel=2
$database=$null
$session=$null
$summary=$null
function Read-Table([string]$Table,[int]$Columns) {
    $view=$database.OpenView("SELECT * FROM $Table")
    try {
        [void]$view.Execute()
        while($null -ne ($row=$view.Fetch())) {
            $fields=@()
            for($i=1;$i -le $Columns;$i++) { $fields+=$row.StringData($i) }
            $fields -join '^'
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($row)
        }
    } finally {
        [void]$view.Close()
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
    }
}

try {
    $database=$installer.OpenDatabase($msi,0)
    $summary=$database.SummaryInformation(0)
    if ($summary.Property(7) -cne 'x64;1041' -or $summary.Property(15) -ne 10) { throw 'Expected x64 Japanese, compressed, no elevation.' }
    $tables=@(Read-Table '_Tables' 1)
    if ('CustomAction' -in $tables -or 'ServiceInstall' -in $tables -or 'RemoveFile' -in $tables) { throw 'Unexpected installer actions.' }
    $properties=@(Read-Table 'Property' 2)
    foreach($expected in 'ProductName^AI Usage Bar Sessions','Manufacturer^Generaft',"ProductVersion^$version",'UpgradeCode^{6E4BC41B-4BA6-41E6-8F6F-1883F3CA7D1C}'){
        if ($expected -cnotin $properties) { throw "Missing property $expected" }
    }
    if ($properties -match '^(ALLUSERS|MSIINSTALLPERUSER)\^') { throw 'Unexpected scope.' }
    $files=@(Read-Table 'File' 8)
    $registry=@(Read-Table 'Registry' 6)
    $shortcuts=@(Read-Table 'Shortcut' 5)
    if ($files.Count -ne 21 -or $registry.Count -ne 21 -or $registry -notmatch '^[^^]+\^1\^Software\\Generaft\\Sessions\\Components\^') { throw 'Unexpected files or registry keys.' }
    if ($shortcuts.Count -ne 1 -or $shortcuts[0] -cne 'StartApp^GeneraftMenu^AIBAR|AI Usage Bar Sessions^CF0001^[#F0001]') { throw 'Unexpected shortcut.' }
    $controls=@(Read-Table 'Control' 10)
    if (!($controls -match '^Welcome\^Start\^PushButton\^.*\^インストール$') -or !($controls -match '^Finished\^Done\^PushButton\^.*\^閉じる$')) { throw 'Check the Japanese button captions.' }
    $events=@(Read-Table 'ControlEvent' 4)
    foreach($required in 'Welcome^Start^EndDialog^Return','Welcome^Cancel^EndDialog^Exit','Maintenance^Remove^Remove^ALL','Finished^Done^EndDialog^Return') {
        if ($required -cnotin $events) { throw "Missing dialog action $required" }
    }
    $ui=@(Read-Table 'InstallUISequence' 3)
    if ('Welcome^NOT Installed AND NOT REMOVE^1200' -cnotin $ui -or 'Finished^^-1' -cnotin $ui) { throw 'Missing confirmation or completion page.' }
    $upgrade=@(Read-Table 'Upgrade' 7)
    $actions=@(Read-Table 'InstallExecuteSequence' 3)
    if ($upgrade.Count -ne 2 -or 'RemoveExistingProducts^PREVIOUSVERSIONS^1501' -cnotin $actions) { throw 'Missing major upgrade.' }
    $admin=@(Read-Table 'AdminExecuteSequence' 1)
    $expectedActions=@('CostInitialize','FileCost','CostFinalize','InstallValidate','InstallInitialize','InstallAdminPackage','InstallFiles','InstallFinalize')
    if (Compare-Object -ReferenceObject $expectedActions -DifferenceObject $admin) { throw 'Unexpected administrative image actions.' }

    # 1 = ignore the installed state. Only run read-only prerequisite and costing steps.
    $session=$installer.OpenPackage($msi,1)
    foreach($step in 'FindRelatedProducts','AppSearch','LaunchConditions','CostInitialize','FileCost','CostFinalize') {
        if ($session.DoAction($step) -ne 1) { throw "Preflight failed at $step" }
    }
    $appDir=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\AI Usage Bar Sessions\'
    if ($session.Property('GeneraftMenu') -ne (Join-Path ([Environment]::GetFolderPath('Programs')) 'Generaft\')) { throw 'Unexpected Start menu folder.' }
    if ($session.Property('ALLUSERS') -or $session.Property('APPDIR') -ne $appDir) { throw 'Unexpected destination.' }
    if ($session.EvaluateCondition('&Main=3') -ne 1) { throw 'Main feature is not scheduled for local installation.' }
    if ($session.EvaluateCondition('REMOVE~="ALL" OR &Main=2') -ne 0) { throw 'Unexpected removal state.' }
    $session.Property('NEWERVERSION')='{90000001-0000-0000-0000-000000000001}'
    if ($session.DoAction('LaunchConditions') -ne 3) { throw 'Downgrade should be blocked.' }
    Write-Output "OK $version - Japanese x64, user scope, prerequisite checks, Start menu, upgrade rules, no custom actions."
} finally {
    foreach($o in @($session,$summary,$database,$installer)) {
        if($null -ne $o) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($o) }
    }
}

$null=New-Item -ItemType Directory -Path $root
$log=Join-Path $root 'administrative-extraction.log'
$argsAdmin=@('/a',('"'+$msi+'"'),'/qn','/norestart',('TARGETDIR="'+$root+'"'),'/Le',('"'+$log+'"'))
$process=Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList $argsAdmin -WindowStyle Hidden -PassThru -Wait
if ($process.ExitCode -ne 0) { throw "msiexec /a failed. See $log" }
$payload=Join-Path $root 'Programs\AI Usage Bar Sessions'
$extracted=@(Get-ChildItem -LiteralPath $payload -File -Recurse)
if ($extracted.Count -ne $files.Count) { throw 'Administrative image file count mismatch.' }
foreach($item in $extracted) {
    $path=$item.FullName.Substring($payload.Length+1)
    $original=Join-Path $sourceRoot $path
    if ((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath $original).Hash) { throw "Incorrect SHA-256: $path" }
}
Write-Output "OK msiexec /a - $($extracted.Count) files matched the Windows release by SHA-256. Product was not installed."
