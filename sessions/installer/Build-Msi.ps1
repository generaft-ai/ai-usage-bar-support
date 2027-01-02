#requires -Version 5.1
# Build a Japanese, per-user MSI from the exact, already staged Windows release.
# No tool downloads, services, elevation, custom actions, or installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][ValidatePattern('^\d{1,3}\.\d{1,3}\.\d{1,5}$')][string]$Version
)
$ErrorActionPreference='Stop'
$sourceRoot=(Get-Item -LiteralPath $Source).FullName
if (-not [IO.Path]::IsPathRooted($Output) -or [IO.Path]::GetExtension($Output) -ine '.msi') { throw 'Provide a full path to an .msi file.' }
$Output=[IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Refusing to replace an existing package. Choose a new output path.' }
$v=[Version]$Version
if ($v.ToString() -ne $Version -or $v.Major -gt 255 -or $v.Minor -gt 255 -or $v.Build -gt 65535) { throw 'Invalid Windows Installer ProductVersion.' }
$main=Join-Path $sourceRoot 'AIUsageBarSessions.exe'
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($main).FileVersion -ne "$Version.0") { throw 'Product and executable versions differ.' }

# Append new files only. Never renumber these component IDs or reuse a retired ID.
# Do not glob the build directory. It can contain test results and personal files.
$files=@(
    'AIUsageBarSessions.exe','ClaudeLine.exe','00-START.pdf','docs\SAMPLE.pdf','docs\SAMPLE.html',
    'LICENSE','README.md','MAIL-LINK.md','RESEARCH.md','RECEIPTS.md','SHARE-SECURITY.md',
    'WebView2-LICENSE.txt','WebView2-NOTICE.txt','receipt-sync.js','relay\Code.gs',
    'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll',
    'runtimes\win-x86\native\WebView2Loader.dll','runtimes\win-arm64\native\WebView2Loader.dll','sakana_sessions.py'
)
$dirs=@{'root'='APPDIR';'docs'='Docs';'relay'='Relay';'runtimes\win-x86\native'='NativeX86';'runtimes\win-arm64\native'='NativeArm'}
$product=('{95F1F04D-37F5-4C52-A67E-2100'+('{0:X2}{1:X2}{2:X4}' -f $v.Major,$v.Minor,$v.Build)+'}')
$upgrade='{6E4BC41B-4BA6-41E6-8F6F-1883F3CA7D1C}'
$work=Join-Path ([IO.Path]::GetTempPath()) ('SessionsMsi-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $work
$stage=Join-Path $work 'Sessions.msi'
$encoding=[Text.Encoding]::GetEncoding(932,[Text.EncoderFallback]::ExceptionFallback,[Text.DecoderFallback]::ExceptionFallback)
$wi=New-Object -ComObject WindowsInstaller.Installer
$db=$null
$summary=$null
function Write-MsiTable([string]$Table,[string]$Fields,[string]$Types,[string]$Keys,[string[]]$Rows) {
    $width=$Fields.Split('^').Length
    foreach($row in $Rows){
        if ($row.Split('^').Length -ne $width -or $row -match "[\r\n\t]") {throw "Bad $Table row: $row"}
    }
    $lines=(@($Fields,$Types,"$Table^$Keys") + $Rows) -join "`r`n"
    [IO.File]::WriteAllText((Join-Path $work "$Table.idt"),($lines.Replace('^',"`t")+"`r`n"),$encoding)
    $db.Import($work,"$Table.idt")
}
function Add-MsiBinary([string]$Table,[string]$Name,[string]$Path) {
    $query=$db.OpenView(('INSERT INTO `{0}` (`Name`, `Data`) VALUES (?, ?)' -f $Table))
    $rec=$wi.CreateRecord(2)
    try{
        $rec.StringData(1)=$Name
        $rec.SetStream(2,$Path)
        $query.Execute($rec)
    } finally {
        $query.Close()
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($rec)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($query)
    }
}

try {
    $components=@()
    $registryRows=@()
    $fileRows=@()
    $links=@()
    $ddf=@('.OPTION EXPLICIT','.Set CabinetNameTemplate=payload.cab','.Set DiskDirectoryTemplate=media',
      '.Set Cabinet=ON','.Set Compress=ON','.Set CompressionType=MSZIP','.Set MaxDiskSize=0',
      '.Set MaxCabinetSize=0','.Set FolderSizeThreshold=0')
    $idx=0
    foreach($name in $files){
        $idx++
        $id='F{0:0000}' -f $idx
        $path=Join-Path $sourceRoot $name
        $item=Get-Item -LiteralPath $path
        if ($item.Length -eq 0 -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Invalid payload file $name" }
        $parent=[IO.Path]::GetDirectoryName($name)
        if (!$parent){$parent='root'}
        $dir=$dirs[$parent]
        $long=$item.Name
        $short=$id+$item.Extension.Substring(0,[Math]::Min(4,$item.Extension.Length))
        $guid='{433BE351-F576-4829-BC6C-2A18D05F'+('{0:X4}' -f $idx)+'}'
        $components+="C$id^$guid^$dir^260^^R$id" # HKCU key path, x64
        $registryRows+="R$id^1^Software\Generaft\Sessions\Components^$id^[ProductCode]^C$id"
        $links+="Main^C$id"
        $ver=''
        if ($item.Extension -in '.exe','.dll') {$ver=$wi.FileVersion($path,$false)}
        $fileRows+="$id^C$id^$short|$long^$($item.Length)^$ver^^512^$idx"
        Copy-Item -LiteralPath $path -Destination (Join-Path $work $id)
        $ddf+=$id
    }
    [IO.File]::WriteAllLines((Join-Path $work 'files.ddf'),$ddf,[Text.Encoding]::ASCII)
    Push-Location -LiteralPath $work
    try{
        $msg=& "$env:SystemRoot\System32\makecab.exe" /F files.ddf
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath media\payload.cab)) {throw ($msg -join ' ')}
    } finally {Pop-Location}

    $db=$wi.OpenDatabase($stage,3)
    [IO.File]::WriteAllText((Join-Path $work 'page.idt'),"`r`n`r`n932`t_ForceCodepage`r`n",[Text.Encoding]::ASCII)
    $db.Import($work,'page.idt')
    $summary=$db.SummaryInformation(16)
    $summary.Property(1)=932
    $summary.Property(2)='Installation Database'
    $summary.Property(3)="AI Usage Bar Sessions $Version"
    $summary.Property(4)='Generaft'
    $summary.Property(7)='x64;1041'
    $summary.Property(9)=[guid]::NewGuid().ToString('B').ToUpperInvariant()
    $summary.Property(14)=500
    $summary.Property(15)=10 # compressed cabinet + LUA, no elevation requested
    $summary.Property(18)='Windows Installer'
    $summary.Property(19)=2
    $summary.Persist()

    Write-MsiTable Property 'Property^Value' 's72^l0' Property @(
        'ProductName^AI Usage Bar Sessions',"ProductVersion^$Version","ProductCode^$product","UpgradeCode^$upgrade",
        'Manufacturer^Generaft','ProductLanguage^1041','DefaultUIFont^Body','INSTALLLEVEL^1',
        'ARPNOMODIFY^1','ARPPRODUCTICON^Sessions.ico',
        'ARPHELPLINK^https://generaft-ai.github.io/ai-usage-bar-support/sessions/customer/',
        'ARPURLINFOABOUT^https://generaft-ai.github.io/ai-usage-bar-support/sessions/customer/privacy/',
        'SecureCustomProperties^PREVIOUSVERSIONS;NEWERVERSION;DOTNETRELEASE'
    )
    Write-MsiTable Directory 'Directory^Directory_Parent^DefaultDir' 's72^S72^l255' Directory @(
        'TARGETDIR^^SourceDir','LocalAppDataFolder^TARGETDIR^.','UserPrograms^LocalAppDataFolder^Programs',
        'APPDIR^UserPrograms^SESSIO~1|AI Usage Bar Sessions','ProgramMenuFolder^TARGETDIR^.','GeneraftMenu^ProgramMenuFolder^Generaft',
        'Docs^APPDIR^docs','Relay^APPDIR^relay','Runtimes^APPDIR^runtimes',
        'RuntimeX86^Runtimes^win-x86','RuntimeArm^Runtimes^WINARM~1|win-arm64',
        'NativeX86^RuntimeX86^native','NativeArm^RuntimeArm^native'
    )
    Write-MsiTable Feature 'Feature^Feature_Parent^Title^Description^Display^Level^Directory_^Attributes' 's38^S38^L64^L255^I2^i2^S72^i2' Feature @(
        'Main^^AI Usage Bar Sessions^Windows アプリと導入ガイド^1^1^APPDIR^8'
    )
    Write-MsiTable Component 'Component^ComponentId^Directory_^Attributes^Condition^KeyPath' 's72^S38^s72^i2^S255^S72' Component $components
    Write-MsiTable Registry 'Registry^Root^Key^Name^Value^Component_' 's72^i2^l255^L255^L0^s72' Registry $registryRows
    Write-MsiTable FeatureComponents 'Feature_^Component_' 's38^s72' 'Feature_^Component_' $links
    Write-MsiTable File 'File^Component_^FileName^FileSize^Version^Language^Attributes^Sequence' 's72^s72^l255^i4^S72^S20^I2^i2' File $fileRows
    Write-MsiTable Media 'DiskId^LastSequence^DiskPrompt^Cabinet^VolumeLabel^Source' 'i2^i2^L64^S255^S32^S72' DiskId @(
        "1^$idx^^#payload.cab^^"
    )
    Add-MsiBinary '_Streams' 'payload.cab' (Join-Path $work 'media\payload.cab')
    Write-MsiTable Icon 'Name^Data' 's72^v0' Name @()
    Add-MsiBinary 'Icon' 'Sessions.ico' (Join-Path $PSScriptRoot '..\Sessions.ico')
    Write-MsiTable Shortcut 'Shortcut^Directory_^Name^Component_^Target^Arguments^Description^Hotkey^Icon_^IconIndex^ShowCmd^WkDir^DisplayResourceDLL^DisplayResourceId^DescriptionResourceDLL^DescriptionResourceId' 's72^s72^l128^s72^s72^S255^L255^I2^S72^I2^I2^S72^S255^I2^S255^I2' Shortcut @(
        'StartApp^GeneraftMenu^AIBAR|AI Usage Bar Sessions^CF0001^[#F0001]^^AI の利用状況を確認します。^^Sessions.ico^0^1^APPDIR^^^^'
    )
    Write-MsiTable Upgrade 'UpgradeCode^VersionMin^VersionMax^Language^Attributes^Remove^ActionProperty' 's38^S20^S20^S255^i4^S255^s72' 'UpgradeCode^VersionMin^VersionMax^Language^Attributes' @(
        "$upgrade^^$Version^^0^^PREVIOUSVERSIONS","$upgrade^$Version^^^2^^NEWERVERSION"
    )
    # AppSearch queries Signature even for a raw registry value, which has no file signature.
    Write-MsiTable Signature 'Signature^FileName^MinVersion^MaxVersion^MinSize^MaxSize^MinDate^MaxDate^Languages' 's72^s255^S20^S20^I4^I4^I4^I4^S255' Signature @()
    Write-MsiTable RegLocator 'Signature_^Root^Key^Name^Type' 's72^i2^s255^S255^I2' Signature_ @(
        'Net48^2^SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full^Release^18'
    )
    Write-MsiTable AppSearch 'Property^Signature_' 's72^s72' 'Property^Signature_' @('DOTNETRELEASE^Net48')
    Write-MsiTable LaunchCondition 'Condition^Description' 's255^l255' Condition @(
        'NOT ALLUSERS^このアプリは現在のユーザー専用です。すべてのユーザー向けにはインストールできません。',
        'Installed OR Msix64^このアプリには x64 版の Windows が必要です。',
        'Installed OR (DOTNETRELEASE AND DOTNETRELEASE >= "#528040")^.NET Framework 4.8 以降が必要です。社内の IT 担当者にご確認ください。',
        'Installed OR NOT NEWERVERSION^新しい版がすでに入っています。スタートから AI Usage Bar Sessions を開いてください。'
    )
    $checks=@('FindRelatedProducts^NOT Installed^25','AppSearch^^50','LaunchConditions^^100')
    $cost=@('CostInitialize^^800','FileCost^^900','CostFinalize^^1000')
    $begin=@('InstallValidate^^1400','InstallInitialize^^1500')
    $seq='Action^Condition^Sequence'
    $col='s72^S255^I2'
    Write-MsiTable InstallExecuteSequence $seq $col Action ($checks+$cost+$begin+@(
        'RemoveExistingProducts^PREVIOUSVERSIONS^1501','ProcessComponents^^1600','UnpublishFeatures^^1800',
        'RemoveShortcuts^^3200','RemoveRegistryValues^^3300','RemoveFiles^^3500','RemoveFolders^^3600',
        'CreateFolders^^3700','InstallFiles^^4000','CreateShortcuts^^4500','WriteRegistryValues^^5000',
        'RegisterUser^^6000','RegisterProduct^^6100','PublishFeatures^^6300','PublishProduct^^6400','InstallFinalize^^6600'
    ))
    Write-MsiTable AdminExecuteSequence $seq $col Action ($cost+$begin+@('InstallAdminPackage^^3900','InstallFiles^^4000','InstallFinalize^^6600'))
    Write-MsiTable AdminUISequence $seq $col Action ($cost+@('ExecuteAction^^1300'))
    Write-MsiTable InstallUISequence $seq $col Action ($checks+$cost+@(
        'Welcome^NOT Installed AND NOT REMOVE^1200','Maintenance^Installed AND NOT (REMOVE OR REINSTALL OR PATCH)^1210',
        'ExecuteAction^^1300','Finished^^-1'
    ))

    Write-MsiTable TextStyle 'TextStyle^FaceName^Size^Color^StyleBits' 's72^l32^i2^I4^I2' TextStyle @(
        'Body^Yu Gothic UI^10^4862250^0','Title^Yu Gothic UI^15^10370877^1','Label^Yu Gothic UI^10^4862250^1'
    )
    Write-MsiTable Dialog 'Dialog^HCentering^VCentering^Width^Height^Attributes^Title^Control_First^Control_Default^Control_Cancel' 's72^i2^i2^i2^i2^i4^L128^s50^S50^S50' Dialog @(
        'Welcome^50^50^390^270^3^[ProductName]^Start^Start^Cancel',
        'Maintenance^50^50^390^185^3^[ProductName]^Cancel^Cancel^Cancel',
        'Finished^50^50^390^185^3^[ProductName]^Done^Done^Done'
    )
    Write-MsiTable Control 'Dialog_^Control^Type^X^Y^Width^Height^Attributes^Property^Text^Control_Next^Help' 's72^s50^s20^i2^i2^i2^i2^I4^S50^L0^S50^L50' 'Dialog_^Control' @(
        'Welcome^Name^Text^18^14^350^26^3^^{\Title}AI Usage Bar Sessions^^',
        'Welcome^Version^Text^19^44^351^20^3^^Generaft    /    Windows x64    /    [ProductVersion]^^',
        'Welcome^Rule^Line^19^69^352^1^3^^^^',
        'Welcome^Scope^Text^19^80^352^18^3^^{\Label}この Windows ユーザーだけにインストールします。^^',
        'Welcome^Location^Text^19^101^352^37^3^^[APPDIR]^^',
        'Welcome^Privacy^Text^19^147^352^40^3^^セットアップは AI の会話や利用履歴を読み取りません。会社のアカウントや外部サービスには接続しません。^^',
        'Welcome^CloseFirst^Text^19^193^352^34^3^^更新する場合は、先に通知領域のアプリアイコンを右クリックし、「終了」を選んでください。^^',
        'Welcome^Start^PushButton^184^234^96^24^3^^インストール^Cancel^',
        'Welcome^Cancel^PushButton^287^234^84^24^3^^キャンセル^Start^',
        'Maintenance^Name^Text^18^14^350^26^3^^{\Title}AI Usage Bar Sessions^^',
        'Maintenance^Ask^Text^19^51^351^30^3^^すでに入っています。使うときは「キャンセル」を押し、スタートで「AI Usage Bar Sessions」を検索してください。^^',
        'Maintenance^Keep^Text^19^86^351^44^3^^削除したいときだけ、先に通知領域からアプリを終了し、「アンインストール」を押します。保存した設定や利用データは残ります。^^',
        'Maintenance^Remove^PushButton^159^145^121^24^3^^アンインストール^Cancel^',
        'Maintenance^Cancel^PushButton^287^145^84^24^3^^キャンセル^Remove^',
        'Finished^Name^Text^18^14^350^26^3^^{\Title}処理が完了しました^^',
        'Finished^Open^Text^19^51^351^79^3^^「閉じる」を押したら、キーボードの Windows キーを押し、「AI Usage Bar Sessions」と入力してアプリを開きます。初めは「見本を見る」をお試しください。^^',
        'Finished^Removed^Text^19^51^351^79^2^^アプリをアンインストールしました。保存した設定や利用データはこの PC に残ります。^^',
        'Finished^Done^PushButton^287^145^84^24^3^^閉じる^Done^'
    )
    Write-MsiTable ControlEvent 'Dialog_^Control_^Event^Argument^Condition^Ordering' 's72^s50^s50^l255^S255^I2' 'Dialog_^Control_^Event^Argument^Condition' @(
        'Welcome^Start^EndDialog^Return^1^1','Welcome^Cancel^EndDialog^Exit^1^1',
        'Maintenance^Remove^Remove^ALL^1^1','Maintenance^Remove^EndDialog^Return^1^2','Maintenance^Cancel^EndDialog^Exit^1^1',
        'Finished^Done^EndDialog^Return^1^1'
    )
    Write-MsiTable ControlCondition 'Dialog_^Control_^Action^Condition' 's72^s50^s50^s255' 'Dialog_^Control_^Action^Condition' @(
        'Finished^Open^Hide^REMOVE~="ALL" OR &Main=2','Finished^Removed^Show^REMOVE~="ALL" OR &Main=2'
    )
    $db.Commit()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)
    $summary=$null
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
    $db=$null
    [IO.File]::Copy($stage,$Output,$false)
    Write-Output "Built AI Usage Bar Sessions $Version for Windows x64 ($idx files)."
} catch {
    $rec=$wi.LastErrorRecord()
    if ($null -ne $rec){ Write-Warning $rec.FormatText() }
    throw
} finally {
    foreach($o in @($summary,$db,$wi)){
        if($null -ne $o){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($o)}
    }
    # Remove only this build's temporary inputs. Never delete the source or output folder.
    foreach($place in @((Join-Path $work 'media'),$work)){
        if(Test-Path -LiteralPath $place -PathType Container){
            Get-ChildItem -LiteralPath $place -File | Remove-Item -Force
            if(!(Get-ChildItem -LiteralPath $place -Force)){Remove-Item -LiteralPath $place}
        }
    }
}
