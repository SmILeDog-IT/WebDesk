[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'bin\WebDesk.exe'),
    [string]$SdkPackage
)

$ErrorActionPreference = 'Stop'
$sdkVersion = '1.0.4078.44'
$sdkHash = 'DC4D1D9168DF26B830398303E50210B6E1729F6CE5A7AC69D2C766852F489962'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "The .NET Framework C# compiler was not found at $compiler"
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$outputFolder = [IO.Path]::GetDirectoryName($output)
$packageName = "microsoft.web.webview2.$sdkVersion.nupkg"
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('WebDesk-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary | Out-Null
$resources = [ordered]@{
    'Microsoft.Web.WebView2.Core.dll'     = 'lib/net462/Microsoft.Web.WebView2.Core.dll'
    'Microsoft.Web.WebView2.WinForms.dll' = 'lib/net462/Microsoft.Web.WebView2.WinForms.dll'
    'WebView2Loader.dll'                  = 'runtimes/win-x64/native/WebView2Loader.dll'
    'WebView2.License.txt'                = 'LICENSE.txt'
}
$download = Join-Path $temporary $packageName

try {
    if ($SdkPackage) {
        $package = (Resolve-Path -LiteralPath $SdkPackage).Path
    } else {
        $package = $download
        $feed = 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2'
        $packageUrl = "$feed/$sdkVersion/$packageName"
        try {
            Invoke-WebRequest -UseBasicParsing -TimeoutSec 15 -Uri $packageUrl -OutFile $package
        } catch {
            $node = Get-Command node -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if (-not $node) { throw }
            $fetch = @'
const fs = require("node:fs");
const [, , url, output] = process.argv;
fetch(url, { signal: AbortSignal.timeout(15000) })
    .then(async response => {
        if (!response.ok) throw new Error("NuGet returned HTTP " + response.status);
        fs.writeFileSync(output, Buffer.from(await response.arrayBuffer()));
    })
    .catch(error => { console.error(error.message); process.exitCode = 1; });
'@
            $fetch | & $node.Source - $packageUrl $package
            if ($LASTEXITCODE -ne 0) { throw 'Could not download the WebView2 SDK. Supply the package with -SdkPackage.' }
        }
    }
    if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $sdkHash) {
        throw 'WebView2 SDK package checksum mismatch.'
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        foreach ($name in $resources.Keys) {
            $entry = $archive.GetEntry($resources[$name])
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $temporary $name))
        }
    } finally {
        $archive.Dispose()
    }

    [IO.Directory]::CreateDirectory($outputFolder) | Out-Null
    $compilerArgs = @(
        '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/define:TRACE', '/utf8output'
        "/out:$output", "/win32icon:$(Join-Path $PSScriptRoot 'WebDesk.ico')"
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Xml.Linq.dll'
        "/reference:$(Join-Path $temporary 'Microsoft.Web.WebView2.Core.dll')"
        "/reference:$(Join-Path $temporary 'Microsoft.Web.WebView2.WinForms.dll')"
    )
    foreach ($name in $resources.Keys) {
        $compilerArgs += "/resource:$(Join-Path $temporary $name),$name"
    }
    foreach ($name in @('Program.cs', 'LauncherWindow.cs', 'WebsiteCatalog.cs', 'WebsiteSettings.cs', 'WebsiteMemoryWindow.cs')) {
        $compilerArgs += (Join-Path $PSScriptRoot $name)
    }

    & $compiler @compilerArgs
    if ($LASTEXITCODE -ne 0) { throw "WebDesk compilation failed with exit code $LASTEXITCODE." }
    Get-Item -LiteralPath $output
} finally {
    foreach ($name in $resources.Keys) {
        $resourceFile = Join-Path $temporary $name
        if ([IO.File]::Exists($resourceFile)) { [IO.File]::Delete($resourceFile) }
    }
    if ([IO.File]::Exists($download)) { [IO.File]::Delete($download) }
    [IO.Directory]::Delete($temporary)
}
