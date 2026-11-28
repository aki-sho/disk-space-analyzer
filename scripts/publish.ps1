[CmdletBinding()]
param([string]$DotNet, [string]$MakeNsis)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$app = Join-Path $root 'src\DiskSpaceAnalyzer.App\DiskSpaceAnalyzer.App.csproj'
if (!$DotNet) {
    $local = Join-Path $root '.tools\dotnet\dotnet.exe'
    $DotNet = if (Test-Path -LiteralPath $local) { $local } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
if (!$MakeNsis) {
    $command = Get-Command makensis -ErrorAction SilentlyContinue
    $candidates = @(
        $command.Source,
        (Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe'),
        (Join-Path $env:LOCALAPPDATA 'electron-builder\Cache\nsis\nsis-3.0.4.1\makensis.exe')
    )
    $MakeNsis = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (!$MakeNsis) { throw 'NSIS 3 の makensis.exe を -MakeNsis で指定してください。' }
$env:DOTNET_CLI_HOME = Join-Path $root '.cache\cli'
$env:NUGET_PACKAGES = Join-Path $root '.cache\packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$product = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup
$version = $product.Version
$work = Join-Path $root ('artifacts\work\' + [guid]::NewGuid().ToString('N'))
$deliver = Join-Path $work 'release'
[IO.Directory]::CreateDirectory($deliver) | Out-Null
$results = Join-Path $root "artifacts\release\v$version\win-x64"
$notice = Join-Path $root 'src\DiskSpaceAnalyzer.App\Resources\Notices.txt'
$guide = Join-Path $root 'packaging\README.txt'

foreach ($mode in 'Installed','Portable','SingleExe') {
    $stage = Join-Path $work $mode
    $single = ($mode -eq 'SingleExe').ToString().ToLowerInvariant()
    & $DotNet publish $app -c Release -r win-x64 --self-contained true --artifacts-path (Join-Path $work "build-$mode") -o $stage "-p:DeploymentMode=$mode" "-p:PublishSingleFile=$single" "-p:IncludeNativeLibrariesForSelfExtract=$single" "-p:EnableCompressionInSingleFile=$single" -p:PublishTrimmed=false -p:NuGetAudit=false --nologo -v quiet
    if ($LASTEXITCODE) { throw "発行に失敗しました ($mode)" }
    if ($mode -eq 'SingleExe') {
        $files = @(Get-ChildItem -LiteralPath $stage -Recurse -File)
        if ($files.Count -ne 1 -or $files[0].Name -ne 'DiskSpaceAnalyzer.exe') { throw "単体EXEの発行先に別のファイルがあります。 $($files.Name -join ', ')" }
        Copy-Item -LiteralPath $files[0].FullName -Destination (Join-Path $deliver 'DiskSpaceAnalyzer.exe')
    } else {
        Copy-Item -LiteralPath $notice -Destination (Join-Path $stage 'LICENSES.txt')
        Copy-Item -LiteralPath $guide -Destination (Join-Path $stage 'README.txt')
    }
}
$installed = Join-Path $work 'Installed'
$portable = Join-Path $work 'Portable'
$zip = Join-Path $deliver 'DiskSpaceAnalyzer_Portable.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($portable, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$removeList = Join-Path $work 'uninstall-files.nsh'
$entries = Get-ChildItem -LiteralPath $installed -Recurse -File
$deletes = foreach ($file in $entries) {
    $relative = [IO.Path]::GetRelativePath($installed, $file.FullName)
    'Delete "$INSTDIR\' + $relative + '"'
}
$folders = Get-ChildItem -LiteralPath $installed -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending
$deletes += foreach ($folder in $folders) { 'RMDir "$INSTDIR\' + [IO.Path]::GetRelativePath($installed, $folder.FullName) + '"' }
[IO.File]::WriteAllLines($removeList, [string[]]$deletes, [Text.UTF8Encoding]::new($true))
$setup = Join-Path $deliver 'DiskSpaceAnalyzer_Setup.exe'
$icon = Join-Path $root 'src\DiskSpaceAnalyzer.App\Resources\App.ico'
& $MakeNsis /V2 /INPUTCHARSET UTF8 "/DAppVersion=$version" "/DFileVersion=$($product.FileVersion)" "/DSetupPath=$setup" "/DSourceDir=$installed" "/DProductIcon=$icon" "/DUninstallFiles=$removeList" (Join-Path $root 'installer\DiskSpaceAnalyzer.nsi')
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'インストーラーの生成に失敗しました。' }
$hashes = Get-ChildItem -LiteralPath $deliver -File | Sort-Object Name | ForEach-Object {
    (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
}
[IO.File]::WriteAllLines((Join-Path $deliver 'SHA256SUMS.txt'), [string[]]$hashes)
[IO.Directory]::CreateDirectory($results) | Out-Null
Get-ChildItem -LiteralPath $deliver -File | Copy-Item -Destination $results
$resolvedWork = (Resolve-Path -LiteralPath $work).Path
$workParent = (Resolve-Path -LiteralPath (Join-Path $root 'artifacts\work')).Path
if ([IO.Path]::GetDirectoryName($resolvedWork) -eq $workParent -and [IO.Path]::GetFileName($resolvedWork) -match '^[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $resolvedWork -Recurse -Force
}
Write-Output "配布物を生成しました。 $results"
