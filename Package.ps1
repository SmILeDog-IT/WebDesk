[CmdletBinding()]
param(
    [string]$Executable = (Join-Path $PSScriptRoot 'bin\WebDesk.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [string]$ExpectedTag
)

$ErrorActionPreference = 'Stop'
$binary = Get-Item -LiteralPath $Executable
if ($binary.Name -cne 'WebDesk.exe') {
    throw 'The release executable must be named WebDesk.exe.'
}
$version = $binary.VersionInfo
$tag = 'v{0}.{1}.{2}' -f $version.FileMajorPart, $version.FileMinorPart, $version.FileBuildPart
if ($version.FileDescription -cne 'WebDesk' -or $version.FilePrivatePart -ne 0) {
    throw 'The executable is not a WebDesk release build.'
}
if ($ExpectedTag -and $ExpectedTag -cne $tag) {
    throw "The tag $ExpectedTag does not match the executable version $tag."
}

$notice = Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null
$archiveName = "WebDesk-$tag-windows-x64.zip"
$archive = Join-Path $output $archiveName
$checksum = "$archive.sha256"
Compress-Archive -LiteralPath $binary.FullName,$notice -DestinationPath $archive -CompressionLevel Optimal -Force
$sha256 = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($checksum, "$sha256  $archiveName" + [char]10)
Get-Item -LiteralPath $archive,$checksum
