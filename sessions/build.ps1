$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$csc=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Path bin -Force | Out-Null
foreach ($name in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','runtimes/win-x86/native/WebView2Loader.dll','runtimes/win-arm64/native/WebView2Loader.dll') {
    if (Test-Path -LiteralPath $name) {
        $out=Join-Path 'bin' $name
        New-Item -ItemType Directory -Path (Split-Path -Parent $out) -Force | Out-Null
        Copy-Item -LiteralPath $name -Destination $out -Force
    }
}
Copy-Item -LiteralPath sakana_sessions.py -Destination bin/sakana_sessions.py -Force
$common=@('/nologo','/langversion:5','/codepage:65001','/utf8output','/optimize+','/r:System.Web.Extensions.dll','/r:System.Web.dll','/r:System.Security.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
$common+=@('/r:System.Runtime.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll','/r:System.Runtime.WindowsRuntime.dll')
foreach($namespace in @("Foundation","Globalization","Graphics","Media","Storage")){$common+="/r:$env:SystemRoot\System32\WinMetadata\Windows.$namespace.winmd"}
$wpf=Join-Path (Split-Path $csc) 'WPF'
$common+=@('/r:bin\Microsoft.Web.WebView2.Core.dll','/r:bin\Microsoft.Web.WebView2.WinForms.dll')
$common+=@("/r:$wpf\UIAutomationClient.dll","/r:$wpf\UIAutomationTypes.dll","/r:$wpf\WindowsBase.dll",'/r:Accessibility.dll')
& $csc @common /target:winexe /resource:relay\Code.gs,InviteRelay.gs /main:UsageSessions.Program /win32manifest:app.manifest /win32icon:Sessions.ico /out:bin\AIUsageBarSessions.exe src\*.cs
if ($LASTEXITCODE) { throw 'App build failed.' }
& $csc @common /target:exe /main:UsageSessions.ClaudeLine /out:bin\ClaudeLine.exe src\ClaudeLine.cs src\Model.cs src\Collectors.cs
if ($LASTEXITCODE) { throw 'Helper build failed.' }
& $csc @common /target:exe /out:bin\CollectorTests.exe src\Collectors.cs src\Model.cs tests\CollectorTests.cs
if ($LASTEXITCODE) { throw 'Test build failed.' }
& .\bin\CollectorTests.exe
if ($LASTEXITCODE) { throw 'Collector checks failed.' }
& $csc @common /target:exe /out:bin\FeedTests.exe src\Collectors.cs src\Model.cs tests\FeedTests.cs
if ($LASTEXITCODE) { throw 'Feed test build failed.' }
& .\bin\FeedTests.exe
if ($LASTEXITCODE) { throw 'Feed checks failed.' }
foreach ($testName in 'MuseTests','MuseSettingsTests','MuseUsageTests','MuseUiTests','MuseWebTests','MuseAccountsTests','MuseRegistrationTests','AllowanceTests','ClaudeHistoryTests','KimiTests','MuseSessionTests','GrokSessionTests','WorkListTests','ClaudeGrokEffortTests','AntigravityTests','SakanaSessionTests','SakanaTests','SakanaUsageTests','BackgroundTests','DuetCardTests','DuetStoreTests','DuetGridTests','DuetSiteTests','AccountRefreshTests','PersonalBookTests','ProfileSourceTests','AgProfileTests','CodexProfileTests','GrokProfileTests','KimiProfileTests','SakanaProfileTests','ProfileRunTests','ClaudeProfileTests','SharingTests','LocalPromptsTests','MorePromptsTests','InvitationTests','BillingTests','CodexPlanTests','MonthlyTests','AutoShareTests','ClaudeGrokPlanTests','AgSakanaPlanTests','KimiPlanTests','AccountTests','ShareProtectionTests','TeamBoardTests','TeamUsageTests','MailRelayTests','RelayHttpTests','InviteLinkTests','FinancePlusTests','ArtifactsTests','FindPromptsTests','DeskTests','GridPerfTests','GuideIntentTests','GuideLocalAITests','GuideTests','UsageReportTests','ReportRefreshTests','WorkUsageCsvTests','WorkGeminiTests','WorkAiTests','WorkMemberTests','WorkMeterTests','OrgOAuthTests','OrgCopilotTests','OrgWorkspaceTests','OrgSyncTests','OrgCatalogTests','OrgLoginTests','ReportActivityTests','UsagePdfTests','MuseActivityTests','SakanaActivityTests','KimiActivityTests','SakanaConversationTests','SakanaExternalTests','SakanaReceiptTests','UsageScheduleTests','WelcomeTests') {
    & $csc @common /target:exe "/main:UsageSessions.$testName" "/out:bin\$testName.exe" src\*.cs "tests\$testName.cs"
    if ($LASTEXITCODE) { throw "Build failed for $testName" }
    & ".\bin\$testName.exe"
    if ($LASTEXITCODE) { throw "$testName failed." }
}
} finally { Pop-Location }
