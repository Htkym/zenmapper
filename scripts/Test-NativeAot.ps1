param(
    [ValidateSet('win-x64', 'linux-x64')]
    [string]$RuntimeIdentifier = 'win-x64'
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../samples/ZenMapper.AotSmoke/ZenMapper.AotSmoke.csproj'
$flags = @('-p:IlcTreatWarningsAsErrors=true')
if ($IsWindows) {
    $where = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio/Installer/vswhere.exe"
    $vs = & $where -latest -prerelease -products "*" -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw "Install MSVC x64 and the Windows SDK." }
    if (!$env:VCToolsInstallDir) {
        $env:Path = "$env:SystemRoot\System32;$env:SystemRoot;$env:ProgramFiles\dotnet;$PSHOME"
        Import-Module "$vs/Common7/Tools/Microsoft.VisualStudio.DevShell.dll"
        Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments "-arch=x64 -host_arch=x64" | Out-Null
    }
    if ((Get-Command link.exe -CommandType Application).Source -notlike "*\VC\Tools\MSVC\*") { throw "Expected the MSVC linker." }
    $flags += '-p:IlcUseEnvironmentalTools=true'
}
$name = if ($RuntimeIdentifier -eq 'win-x64') { 'ZenMapper.AotSmoke.exe' } else { 'ZenMapper.AotSmoke' }
foreach ($tfm in 'net10.0', 'net11.0') {
    $output = Join-Path $PSScriptRoot "../artifacts/aot-smoke/$tfm/$RuntimeIdentifier"
    dotnet publish $project -c Release -f $tfm -r $RuntimeIdentifier -o $output -warnaserror @flags
    if ($LASTEXITCODE) { throw "Native AOT publish failed for $tfm with exit code $LASTEXITCODE" }
    & (Join-Path $output $name) --verify
    if ($LASTEXITCODE) { throw "Native AOT verification failed for $tfm with exit code $LASTEXITCODE" }
}
