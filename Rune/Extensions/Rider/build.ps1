#Requires -Version 7.0
param([Parameter(Mandatory=$true)][string]$RiderHome)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$jdk=Join-Path $RiderHome 'jbr/bin'
$build=Join-Path $PSScriptRoot 'build'
$stage=Join-Path $build 'stage/rune'
New-Item -ItemType Directory -Force -Path "$build/classes","$stage/lib","$stage/bundle/syntaxes","$stage/server","$repoRoot/artifacts/rune" | Out-Null
$sources=Get-ChildItem (Join-Path $PSScriptRoot 'src/main/java') -Recurse -Filter *.java | Select-Object -ExpandProperty FullName
& "$jdk/javac.exe" -encoding UTF-8 -classpath "$RiderHome/lib/*;$RiderHome/plugins/textmate-plugin/lib/modules/*" -d "$build/classes" @sources
if($LASTEXITCODE -ne 0){throw 'Rider plugin compilation failed.'}
$jarStream=[IO.File]::Open("$stage/lib/rune.jar",[IO.FileMode]::Create)
$jar=[IO.Compression.ZipArchive]::new($jarStream,[IO.Compression.ZipArchiveMode]::Create)
try {
 foreach($sourceRoot in @("$build/classes",(Join-Path $PSScriptRoot 'src/main/resources'))) {
  foreach($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File) {
   $entry=[IO.Path]::GetRelativePath($sourceRoot,$file.FullName).Replace('\','/')
   [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($jar,$file.FullName,$entry) | Out-Null
  }
 }
} finally {$jar.Dispose();$jarStream.Dispose()}
$shared=Join-Path $PSScriptRoot '../Shared'
Copy-Item -LiteralPath "$shared/rune.tmLanguage.json","$shared/slang.tmLanguage.json","$shared/scroll.tmLanguage.json" -Destination "$stage/bundle/syntaxes" -Force
Copy-Item -LiteralPath "$shared/language-configuration.json","$shared/scroll-language-configuration.json","$shared/SLANG-GRAMMAR-LICENSE.txt","$shared/APACHE-2.0.txt","$shared/YAMLDOTNET-LICENSE.txt","$shared/THIRD-PARTY-NOTICES.md" -Destination "$stage/bundle" -Force
@'
{"name":"rune-textmate","displayName":"Rune","version":"0.10.1","contributes":{"languages":[{"id":"rune","extensions":[".rune",".runemodule",".runebase"],"configuration":"./language-configuration.json"},{"id":"scroll","extensions":[".scroll"],"configuration":"./scroll-language-configuration.json"}],"grammars":[{"language":"scroll","scopeName":"source.scroll","path":"./syntaxes/scroll.tmLanguage.json"},{"language":"rune","scopeName":"source.rune","path":"./syntaxes/rune.tmLanguage.json"},{"scopeName":"source.slang","path":"./syntaxes/slang.tmLanguage.json"}]}}
'@ | Set-Content "$stage/bundle/package.json"
dotnet publish "$repoRoot/Rune/Rune.LanguageServer/Rune.LanguageServer.csproj" -c Release --no-restore --self-contained false -o "$stage/server"
if($LASTEXITCODE -ne 0){throw 'Bundled language server publish failed.'}
$pluginZip=Join-Path $repoRoot 'artifacts/rune/rune-rider-0.10.1.zip'
$bundleZip=Join-Path $repoRoot 'artifacts/rune/rune-textmate-0.10.1.zip'
if(Test-Path -LiteralPath $pluginZip){Remove-Item -LiteralPath $pluginZip}
if(Test-Path -LiteralPath $bundleZip){Remove-Item -LiteralPath $bundleZip}
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $build 'stage'),$pluginZip)
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $stage 'bundle'),$bundleZip)
Write-Output "RIDER_PLUGIN_AND_TEXTMATE_PACKAGED: $pluginZip"



