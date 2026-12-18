#Requires -Version 7.0
param(
 [Parameter(Mandatory=$true)][string]$RiderHome,
 [string]$SlangCompilerPath="slangc",
 [string]$ToolchainCachePath="",
 [int]$TimeoutSeconds=120
)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
& (Join-Path $PSScriptRoot 'build.ps1') -RiderHome $RiderHome
$reportRoot=Join-Path $repoRoot 'artifacts/rune-rider-test'
# Each IDE run needs a fresh recovery/cache profile: this test deliberately edits unsaved documents.
$testRoot=Join-Path $reportRoot ('run-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path "$testRoot/workspace","$testRoot/config","$testRoot/system","$testRoot/log","$testRoot/plugins","$testRoot/plugins/rune-tests/lib","$testRoot/test-classes"|Out-Null
# Registry is persisted in ide.general.xml in SDK 262; a JVM property alone does not override it.
New-Item -ItemType Directory -Force -Path "$testRoot/config/options"|Out-Null
[IO.File]::WriteAllText("$testRoot/config/options/ide.general.xml",'<application><component name="Registry"><entry key="ide.experimental.ui.onboarding" value="false" /></component></application>')
[IO.File]::WriteAllText("$testRoot/config/options/AIOnboardingPromoWindowAdvisor.xml",'<application><component name="AIOnboardingPromoWindowAdvisor"><option name="shouldShowNextTime" value="NO" /><option name="wasShown" value="true" /></component></application>')
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $repoRoot 'artifacts/rune/rune-rider-0.9.2.zip'),"$testRoot/plugins",$true)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src/test/resources/rider-test.rune') -Destination "$testRoot/workspace/rider-test.rune" -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'Rune/Tests/Assets/attachments.rune') -Destination "$testRoot/workspace/attachments.rune" -Force
$classpath="$RiderHome/lib/*;$RiderHome/plugins/textmate-plugin/lib/modules/*;$testRoot/plugins/rune/lib/rune.jar"
Copy-Item -LiteralPath (Join-Path $repoRoot 'Rune/Tests/Assets/preset.scroll') -Destination "$testRoot/workspace/preset-config.scroll" -Force
$demoRoot=Join-Path $testRoot 'workspace/NestedScrollDemo'
New-Item -ItemType Directory -Path $demoRoot | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'RenderWorkbench/ScrollDemo/Assets') -Destination $demoRoot -Recurse
& "$RiderHome/jbr/bin/javac.exe" -encoding UTF-8 -classpath $classpath -d "$testRoot/test-classes" (Join-Path $PSScriptRoot 'src/test/java/org/igdrasil/rune/RuneIntegrationActivity.java')
if($LASTEXITCODE -ne 0){throw 'Rider integration test plugin compilation failed.'}
$stream=[IO.File]::Open("$testRoot/plugins/rune-tests/lib/rune-tests.jar",[IO.FileMode]::Create)
$zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
try {
 foreach($sourceRoot in @("$testRoot/test-classes",(Join-Path $PSScriptRoot 'src/test/resources'))) {
  foreach($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File){
   [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,[IO.Path]::GetRelativePath($sourceRoot,$file.FullName).Replace('\','/'))|Out-Null
  }
 }
}finally{$zip.Dispose();$stream.Dispose()}
$report=Join-Path $testRoot 'report.txt'
if(Test-Path -LiteralPath $report){Move-Item -LiteralPath $report -Destination "$testRoot/report-previous-$([Guid]::NewGuid().ToString('N')).txt"}
$vm=Get-Content (Join-Path $RiderHome 'bin/rider64.exe.vmoptions')
$vm+=@("-Didea.config.path=$testRoot/config","-Didea.system.path=$testRoot/system","-Didea.plugins.path=$testRoot/plugins","-Didea.log.path=$testRoot/log","-Didea.initially.ask.config=never","-Dide.show.tips.on.startup.default.value=false","-Djb.consents.confirmation.enabled=false","-Didea.trust.all.projects=true","-Drune.integration.report=$report","-Drune.integration.slang=$SlangCompilerPath","-Drune.integration.cache=$ToolchainCachePath")
$vm|Set-Content "$testRoot/test.vmoptions"
$oldOptions=$env:RIDER_VM_OPTIONS
try {
 $env:RIDER_VM_OPTIONS="$testRoot/test.vmoptions"
 $process=Start-Process (Join-Path $RiderHome 'bin/rider64.exe') -ArgumentList @('nosplash',('"'+$testRoot+'/workspace"')) -WindowStyle Hidden -PassThru
 $deadline=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
 while(-not (Test-Path -LiteralPath $report) -and [DateTime]::UtcNow -lt $deadline -and -not $process.HasExited){Start-Sleep -Milliseconds 200}
 if(-not (Test-Path -LiteralPath $report)){
  if(-not $process.HasExited){$process.Kill($true);$process.WaitForExit(5000)|Out-Null}
  throw "Rider integration test did not finish. Inspect $testRoot/log/idea.log"
 }
 $result=[IO.File]::ReadAllText($report);Write-Output $result
 Copy-Item -LiteralPath $report -Destination (Join-Path $reportRoot 'report.txt') -Force
 if(-not $process.WaitForExit(15000)){$process.Kill($true);$process.WaitForExit(5000)|Out-Null}
 if(-not $result.StartsWith('RIDER_ACTUAL_IDE_OK')){throw $result}
}finally{$env:RIDER_VM_OPTIONS=$oldOptions}


