[CmdletBinding()]
param([string]$DotNet, [string]$MakeNsis, [string]$MakeAppx, [string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$sdkVersion = (Get-Content -Raw -LiteralPath (Join-Path $root 'global.json') | ConvertFrom-Json).sdk.version
$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
if (!$DotNet) {
    $local = Join-Path $root ".tools\dotnet-$sdkVersion\dotnet.exe"
    $DotNet = if (Test-Path -LiteralPath $local) { $local } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
if (!$MakeNsis) {
    $candidates = @(
        (Join-Path $root '.tools\nsis-3.13\makensis.exe'),
        (Get-Command makensis -ErrorAction SilentlyContinue).Source,
        (Join-Path $programFilesX86 'NSIS\makensis.exe')
    )
    $MakeNsis = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (!$MakeNsis) { throw 'NSIS 3.13 の makensis.exe を -MakeNsis で指定してください。' }
$nsisVersion = "$(& $MakeNsis /VERSION)".Trim()
if ($LASTEXITCODE -or $nsisVersion -ne 'v3.13') { throw "NSIS 3.13 が必要です。実際のバージョン $nsisVersion" }
$nsisLicense = Join-Path ([IO.Path]::GetDirectoryName((Resolve-Path -LiteralPath $MakeNsis).Path)) 'COPYING'
if (!(Test-Path -LiteralPath $nsisLicense -PathType Leaf)) { throw 'NSIS の配布元に付属する COPYING がありません。' }
if (!$MakeAppx) {
    $MakeAppx = (Get-Command makeappx -ErrorAction SilentlyContinue).Source
    if (!$MakeAppx) {
        $kit = Join-Path $programFilesX86 'Windows Kits\10\bin'
        $MakeAppx = Get-ChildItem -LiteralPath $kit -Directory -ErrorAction SilentlyContinue |
            Where-Object Name -Match '^10\.\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName 'x64\makeappx.exe' } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    }
}
if (!$MakeAppx) { throw 'Windows SDK の makeappx.exe を -MakeAppx で指定してください。' }

$env:DOTNET_CLI_HOME = Join-Path $root '.cache\cli'
$env:NUGET_PACKAGES = Join-Path $root '.cache\packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$product = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup
$version = $product.Version
$packageName = $product.Product.Replace(' ', '')
$results = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $root "artifacts\release\v$version\win-x64" }
if (Test-Path -LiteralPath $results) { throw "配布先が既にあります。別の -OutputDirectory を指定してください。 $results" }

$work = Join-Path $root ('artifacts\work\' + [guid]::NewGuid().ToString('N'))
$deliver = Join-Path $work 'release'
$source = Join-Path $work 'source'
[IO.Directory]::CreateDirectory($deliver) | Out-Null
# Explicit paths let Git read this checkout without changing user-level configuration.
$git = @('-C', $root, '--git-dir=.git', '--work-tree=.')
$baseCommit = & git @git rev-parse HEAD
if ($LASTEXITCODE) { throw 'Git の基準コミットを確認できませんでした。' }
$paths = & git @git -c core.quotepath=false ls-files --cached --others --exclude-standard
if ($LASTEXITCODE -or !$paths) { throw 'ビルド対象ファイルを取得できませんでした。' }
$sourceHashes = [ordered]@{}
foreach ($relative in ($paths | Sort-Object -Unique)) {
    $from = [IO.Path]::GetFullPath((Join-Path $root $relative))
    if (!$from.StartsWith("$root\", [StringComparison]::OrdinalIgnoreCase)) { throw "ワークスペース外のファイルです。 $relative" }
    if (!(Test-Path -LiteralPath $from -PathType Leaf)) { continue }
    $to = Join-Path $source $relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to)) | Out-Null
    Copy-Item -LiteralPath $from -Destination $to
    $sourceHashes[$relative] = (Get-FileHash -LiteralPath $to).Hash.ToLowerInvariant()
}
$sourceList = ($sourceHashes.GetEnumerator() | ForEach-Object { "$($_.Value)  $($_.Key)" }) -join [char]10
$fingerprint = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($sourceList))).ToLowerInvariant()
$app = Join-Path $source 'src\DiskSpaceAnalyzer.App\DiskSpaceAnalyzer.App.csproj'
$notice = Join-Path $source 'src\DiskSpaceAnalyzer.App\Resources\Notices.txt'
$icon = Join-Path $source 'src\DiskSpaceAnalyzer.App\Resources\App.ico'
Push-Location $source
try {
    $actualSdk = & $DotNet --version
    if ($LASTEXITCODE) { throw ".NET SDK $sdkVersion を読み込めませんでした。" }
    $runtimeVersions = [ordered]@{}
    foreach ($mode in 'Installed','Portable','SingleExe','Store') {
        $stage = Join-Path $work $mode
        $build = Join-Path $work "build-$mode"
        $single = ($mode -eq 'SingleExe').ToString().ToLowerInvariant()
        & $DotNet publish $app -c Release -r win-x64 --self-contained true --artifacts-path $build -o $stage "-p:DeploymentMode=$mode" "-p:SourceRevisionId=$fingerprint" "-p:PublishSingleFile=$single" "-p:IncludeNativeLibrariesForSelfExtract=$single" "-p:EnableCompressionInSingleFile=$single" -p:PublishTrimmed=false --nologo -v quiet
        if ($LASTEXITCODE) { throw "発行に失敗しました ($mode)" }
        $config = Get-ChildItem -LiteralPath $build -Recurse -Filter 'DiskSpaceAnalyzer.runtimeconfig.json' | Select-Object -First 1
        if (!$config) { throw "自己完結型ランタイム構成がありません ($mode)" }
        $frameworks = @((Get-Content -Raw -LiteralPath $config.FullName | ConvertFrom-Json).runtimeOptions.includedFrameworks)
        $runtimeVersions[$mode] = [ordered]@{}
        foreach ($frameworkName in 'Microsoft.NETCore.App','Microsoft.WindowsDesktop.App') {
            $runtimeVersion = ($frameworks | Where-Object name -EQ $frameworkName).version
            if ($runtimeVersion -ne '10.0.16') { throw "$frameworkName 10.0.16 が必要です ($mode)。実際のバージョン $runtimeVersion" }
            $runtimeVersions[$mode][$frameworkName] = $runtimeVersion
        }
        if ($mode -eq 'SingleExe') {
            $files = @(Get-ChildItem -LiteralPath $stage -Recurse -File)
            if ($files.Count -ne 1 -or $files[0].Name -ne 'DiskSpaceAnalyzer.exe') { throw "単体EXEの発行先に別のファイルがあります。 $($files.Name -join ', ')" }
            Copy-Item -LiteralPath $files[0].FullName -Destination (Join-Path $deliver "$packageName.exe")
            continue
        }
        if ($mode -eq 'Portable') {
            Rename-Item -LiteralPath (Join-Path $stage 'DiskSpaceAnalyzer.exe') -NewName "$packageName.exe"
        }
        Copy-Item -LiteralPath $notice -Destination (Join-Path $stage 'LICENSES.txt')
        foreach ($document in 'LICENSE','EULA.txt','PRIVACY.md','THIRD_PARTY_NOTICES.md') {
            Copy-Item -LiteralPath (Join-Path $source $document) -Destination $stage
        }
        Copy-Item -LiteralPath (Join-Path $source 'packaging\README.txt') -Destination $stage
    }
}
finally {
    Pop-Location
}

$installed = Join-Path $work 'Installed'
$portable = Join-Path $work 'Portable'
$store = Join-Path $work 'Store'
$manifest = Join-Path $store 'AppxManifest.xml'
Copy-Item -LiteralPath (Join-Path $source 'packaging\AppxManifest.xml') -Destination $manifest
$identity = ([xml](Get-Content -Raw -LiteralPath $manifest)).Package.Identity
$storeVersion = [version]$identity.Version
# Store uses a positive major version and reserves the fourth component.
if ($version -notmatch '^0\.9\.0-preview\.(\d+)$' -or $storeVersion -ne [version]"1.0.$($Matches[1]).0") {
    throw 'プレビュー版のアプリと Store パッケージのバージョンが一致しません。'
}
Add-Type -AssemblyName System.Drawing.Common
$assetDir = Join-Path $store 'Assets'
[IO.Directory]::CreateDirectory($assetDir) | Out-Null
$appIcon = [Drawing.Icon]::new($icon, 256, 256)
$bitmap = $appIcon.ToBitmap()
try {
    foreach ($asset in @{ StoreLogo = 50; Square150x150Logo = 150; Square44x44Logo = 44 }.GetEnumerator()) {
        $image = [Drawing.Bitmap]::new($asset.Value, $asset.Value, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $canvas = [Drawing.Graphics]::FromImage($image)
        try {
            $canvas.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $canvas.DrawImage($bitmap, 0, 0, $asset.Value, $asset.Value)
            $image.Save((Join-Path $assetDir "$($asset.Key).png"), [Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $canvas.Dispose()
            $image.Dispose()
        }
    }
}
finally {
    $bitmap.Dispose()
    $appIcon.Dispose()
}
$msix = Join-Path $deliver ('{0}_Store_x64.msix' -f $packageName)
$packLog = & $MakeAppx pack /d $store /p $msix
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $msix -PathType Leaf)) {
    $packLog | Write-Output
    throw 'Store パッケージの生成に失敗しました。'
}

Copy-Item -LiteralPath $nsisLicense -Destination (Join-Path $installed 'NSIS-LICENSE.txt')
@(
    "NSIS $nsisVersion",
    'License: https://nsis.sourceforge.io/License',
    'Source: https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/nsis-3.13-src.tar.bz2/'
) | Set-Content -LiteralPath (Join-Path $installed 'NSIS-SOURCE.txt') -Encoding utf8
$zip = Join-Path $deliver ('{0}_Portable.zip' -f $packageName)
[IO.Compression.ZipFile]::CreateFromDirectory($portable, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$removeList = Join-Path $work 'uninstall-files.nsh'
$deletes = @('!macro RemoveAppPayload Root')
$deletes += Get-ChildItem -LiteralPath $installed -Recurse -File | ForEach-Object {
    'Delete "${Root}\' + [IO.Path]::GetRelativePath($installed, $_.FullName) + '"'
}
$deletes += Get-ChildItem -LiteralPath $installed -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
    'RMDir "${Root}\' + [IO.Path]::GetRelativePath($installed, $_.FullName) + '"'
}
$deletes += '!macroend'
[IO.File]::WriteAllLines($removeList, [string[]]$deletes, [Text.UTF8Encoding]::new($true))
$setup = Join-Path $deliver ('{0}_Setup.exe' -f $packageName)
$eula = Join-Path $work 'EULA.txt'
$eulaText = Get-Content -Raw -LiteralPath (Join-Path $source 'EULA.txt')
[IO.File]::WriteAllText($eula, $eulaText, [Text.UnicodeEncoding]::new($false, $true))
& $MakeNsis /V2 /INPUTCHARSET UTF8 "/DProductName=$($product.Product)" "/DAppVersion=$version" "/DFileVersion=$($product.FileVersion)" "/DCopyright=$($product.Copyright)" "/DSetupPath=$setup" "/DSourceDir=$installed" "/DProductIcon=$icon" "/DUninstallFiles=$removeList" "/DEulaPath=$eula" (Join-Path $source 'installer\DiskSpaceAnalyzer.nsi')
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'インストーラーの生成に失敗しました。' }

[ordered]@{
    product = $product.Product
    version = $version
    fileVersion = $product.FileVersion
    baseCommit = $baseCommit
    sourceSha256 = $fingerprint
    sourceFiles = $sourceHashes
    dotnetSdk = $actualSdk
    runtimes = $runtimeVersions
    nsisVersion = $nsisVersion
    nsisSha256 = (Get-FileHash -LiteralPath $MakeNsis).Hash.ToLowerInvariant()
    makeAppxVersion = (Get-Item -LiteralPath $MakeAppx).VersionInfo.FileVersion
    msixIdentity = $identity.Name
    msixVersion = $identity.Version
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $deliver 'BUILDINFO.json') -Encoding utf8
$hashes = Get-ChildItem -LiteralPath $deliver -File | Sort-Object Name | ForEach-Object {
    (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
}
[IO.File]::WriteAllLines((Join-Path $deliver 'SHA256SUMS.txt'), [string[]]$hashes)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($results)) | Out-Null
Move-Item -LiteralPath $deliver -Destination $results
Write-Output "配布物を生成しました。 $results"
Write-Output "ソーススナップショット。 $source"
