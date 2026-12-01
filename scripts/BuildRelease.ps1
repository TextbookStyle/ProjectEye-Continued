[CmdletBinding()]
param(
    [string]$ReferenceRoot,
    [switch]$SkipRestore,
    [switch]$SkipArchive
)

$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$root = Join-Path $PWD 'artifacts\ci'
$solution = Join-Path $PWD 'src\Local\ProjectEye\ProjectEye.Local.sln'
$debug = Join-Path $root 'debug'
$release = Join-Path $root 'release'
$publish = Join-Path $root 'publish'
$settings = Join-Path $root ('winui-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $root, $publish | Out-Null

if (!$ReferenceRoot) {
    $dependencies = Join-Path $root 'dependencies'
    & nuget install Microsoft.NETFramework.ReferenceAssemblies.net45 -Version 1.0.3 -ExcludeVersion -NonInteractive -OutputDirectory $dependencies
    if ($LASTEXITCODE -ne 0) { throw 'Could not restore .NET Framework 4.5 reference assemblies.' }
    $ReferenceRoot = Join-Path $dependencies 'Microsoft.NETFramework.ReferenceAssemblies.net45\build'
}
$ReferenceRoot = (Resolve-Path -LiteralPath $ReferenceRoot).Path
$references = Join-Path $ReferenceRoot '.NETFramework\v4.5'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
if (!$msbuild) { throw 'Could not locate 64-bit Visual Studio MSBuild.' }
$csc = Join-Path (Split-Path (Split-Path $msbuild)) 'Roslyn\csc.exe'

$restore = @()
if (!$SkipRestore) { $restore = @('/restore', '/p:RestorePackagesConfig=true') }
& $msbuild $solution @restore "/p:TargetFrameworkRootPath=$ReferenceRoot" /p:Configuration=Debug "/p:OutDir=$debug" /nologo /v:minimal /m:1
if ($LASTEXITCODE -ne 0) { throw 'Debug build failed.' }
& $msbuild $solution "/p:TargetFrameworkRootPath=$ReferenceRoot" /p:Configuration=Release "/p:OutDir=$release" /nologo /v:minimal /m:1
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

$winUiRestore = @()
if ($SkipRestore) { $winUiRestore = @('--no-restore') }
& dotnet publish 'src/Local/ProjectEye.Settings/ProjectEye.Settings.csproj' -c Release -o $settings @winUiRestore
if ($LASTEXITCODE -ne 0) { throw 'WinUI settings build failed.' }

$fixture = Join-Path $root ('smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $fixture | Out-Null
Copy-Item -Path (Join-Path $debug '*') -Destination $fixture -Recurse
Copy-Item -LiteralPath $settings -Destination (Join-Path $fixture 'Settings') -Recurse
$standard = @('mscorlib.dll','System.dll','System.Core.dll','WindowsBase.dll','PresentationCore.dll',
    'PresentationFramework.dll','System.Xaml.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Xml.dll','System.Xml.Linq.dll') |
    ForEach-Object { "/reference:$(Join-Path $references $_)" }
$test = Join-Path $fixture 'SettingsSmoke.exe'
& $csc /nologo /noconfig /nostdlib+ /target:exe "/out:$test" "/reference:$fixture\ProjectEye.exe" "/reference:$fixture\Project1.UI.dll" @standard (Join-Path $PWD 'tests\SettingsSmoke.cs')
if ($LASTEXITCODE -ne 0) { throw 'Could not compile settings smoke tests.' }

$app = Join-Path $release 'ProjectEye.exe'
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($app).ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+(?:-(?:dev|alpha|beta))?$' -or
    [Reflection.AssemblyName]::GetAssemblyName($app).Version.ToString(3) -ne ($version -split '-', 2)[0]) {
    throw 'Release executable has inconsistent version information.'
}
$stdout = Join-Path $root 'smoke-results.log'
$stderr = Join-Path $root 'smoke-errors.log'
$process = Start-Process -FilePath $test -ArgumentList $version -WorkingDirectory $fixture -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
if (!$process.WaitForExit(75000)) {
    Stop-Process -Id $process.Id
    throw 'Settings smoke tests timed out.'
}
Get-Content -LiteralPath $stdout
Get-Content -LiteralPath $stderr
if ($process.ExitCode -ne 0) { throw 'Settings smoke tests failed.' }

$stage = Join-Path $root ('package-' + [Guid]::NewGuid().ToString('N'))
$files = @('ProjectEye.exe','ProjectEyeUp.exe','ProjectEyeBug.exe','Project1.UI.dll',
    'x86\SQLite.Interop.dll','x64\SQLite.Interop.dll')
New-Item -ItemType Directory -Force $stage | Out-Null
foreach ($file in $files) {
    $target = Join-Path $stage $file
    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
    Copy-Item -LiteralPath (Join-Path $release $file) -Destination $target
}
foreach ($file in Get-ChildItem -LiteralPath $release -Filter '*.exe.config') {
    Copy-Item -LiteralPath $file.FullName -Destination $stage
}
Copy-Item -LiteralPath $settings -Destination (Join-Path $stage 'Settings') -Recurse
Copy-Item -LiteralPath 'LICENSE','README.md' -Destination $stage
if ($SkipArchive) {
    Write-Output "Staged ProjectEye $version at $stage"
    return
}
$archive = Join-Path $publish 'ProjectEye.zip'
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive -Force
$version | Set-Content -LiteralPath (Join-Path $publish 'version.txt') -Encoding ascii
Write-Output "Packaged ProjectEye $version at $archive"
