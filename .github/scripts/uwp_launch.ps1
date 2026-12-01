<#
.SYNOPSIS
Activates the installed UWP test app for one launch, waits for it to close, prints the result file it wrote and
fails unless every check in it passed.

.PARAMETER PackageName
The package identity name from the app's Package.appxmanifest.

.PARAMETER Launch
The launch the app runs: offline, online or backend.

.PARAMETER ServerUrl
The Countly server URL the SDK uses in this launch.

.PARAMETER TimeoutSeconds
How long the launch may run before it is stopped and counted as failed.
#>
param(
    [Parameter(Mandatory = $true)] [string] $PackageName,
    [Parameter(Mandatory = $true)] [string] $Launch,
    [Parameter(Mandatory = $true)] [string] $ServerUrl,
    [int] $TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'

# A UWP app takes launch arguments only through activation, which the shell's ApplicationActivationManager provides.
Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;

namespace UwpLaunch
{
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IApplicationActivationManager
    {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    internal class ApplicationActivationManager
    {
    }

    /// <summary>
    /// Activates a packaged app with launch arguments.
    /// </summary>
    public static class Activator
    {
        /// <summary>
        /// Activates the app and returns the ID of its process.
        /// </summary>
        public static uint Activate(string appUserModelId, string arguments)
        {
            IApplicationActivationManager manager = (IApplicationActivationManager)new ApplicationActivationManager();
            uint processId;
            manager.ActivateApplication(appUserModelId, arguments, 0, out processId);
            return processId;
        }
    }
}
'@

$package = Get-AppxPackage -Name $PackageName
if (-not $package) {
    Write-Output "::error title=UWP launch $Launch::The package $PackageName is not installed."
    exit 1
}

$resultFile = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalState\results-$Launch.txt"
Remove-Item -Path $resultFile -ErrorAction SilentlyContinue

$processId = [UwpLaunch.Activator]::Activate("$($package.PackageFamilyName)!App", "$Launch $ServerUrl")
Write-Output "Launch $Launch runs as process $processId."
$process = Get-Process -Id $processId -ErrorAction SilentlyContinue
$timedOut = $process -and -not $process.WaitForExit($TimeoutSeconds * 1000)
if ($timedOut) {
    Stop-Process -Id $processId -Force
    Write-Output "::error title=UWP launch $Launch::The app did not close within $TimeoutSeconds seconds."
}

if (-not (Test-Path -Path $resultFile)) {
    # The app writes an exception thrown before the launch started to results-app.txt.
    $appResultFile = Join-Path (Split-Path -Path $resultFile) 'results-app.txt'
    if (Test-Path -Path $appResultFile) {
        Get-Content -Path $appResultFile | Write-Output
    }
    Write-Output "::error title=UWP launch $Launch::The app wrote no result file ($resultFile)."
    exit 1
}

$lines = @(Get-Content -Path $resultFile)
$lines | Write-Output
if ($timedOut -or $lines.Count -eq 0 -or $lines[-1] -ne 'DONE failures=0' -or ($lines -match '^\[FAIL\]')) {
    Write-Output "::error title=UWP launch $Launch::Not every check passed."
    exit 1
}
