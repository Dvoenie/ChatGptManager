param([string]$Compiler, [switch]$SmokeTest)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = (Get-Content VERSION -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$' -or (Get-Item GptManager.exe).VersionInfo.ProductVersion -ne "$version.0") {
    throw 'Build the matching GptManager.exe first.'
}
if (!$Compiler) {
    $tools = Join-Path $env:TEMP ("GPTManager-Inno-" + [guid]::NewGuid())
    New-Item -ItemType Directory -Path $tools | Out-Null
    $package = Join-Path $tools 'inno.zip'
    Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/7.1.1/tools.innosetup.7.1.1.nupkg' -OutFile $package -UseBasicParsing
    if ((Get-FileHash $package -Algorithm SHA256).Hash -ne '116CC1548C861F2F9BB9AEF9B3017ED834E49804B6435853A8B6BA2E8F76BA67') {
        throw 'Unexpected Inno Setup package checksum.'
    }
    Expand-Archive $package -DestinationPath $tools
    $Compiler = Join-Path $tools 'tools\ISCC.exe'
}
function Build-SetupPackage([string[]]$Options) {
    & $Compiler '/Qp' "/DAppVersion=$version" @Options 'Setup.iss'
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup build failed.' }
}
Build-SetupPackage @()
$setup = 'GPT-Manager-Setup-x64.exe'
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
"$hash  $setup" | Set-Content SHA256-Setup.txt -Encoding ascii
if ($SmokeTest) {
    # Never register a test installation or touch the real profile folder.
    $work = Join-Path $env:TEMP ("GPTManager-Test-" + [guid]::NewGuid())
    $target = Join-Path $work 'Test App'
    $data = Join-Path $target 'Data'
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    Build-SetupPackage @('/DSmokeTest', "/O$work")
    $marker = Join-Path $data 'marker.txt'
    Set-Content $marker 'preserve'
    foreach ($lang in 'english','russian') {
        $p = Start-Process (Join-Path $work $setup) -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=$lang /DIR=""$target""" -PassThru -WindowStyle Hidden
        if (!$p.WaitForExit(60000) -or $p.ExitCode -ne 0) { throw "Setup failed: $lang" }
        foreach ($file in 'GptManager.exe','README.txt') {
            if ((Get-FileHash $file).Hash -ne (Get-FileHash (Join-Path $target $file)).Hash) { throw "Mismatch: $file" }
        }
        if ((Get-Content $marker) -ne 'preserve') { throw 'Setup modified user data' }
        if ((Get-Content (Join-Path $data 'language.txt')) -ne 'en') { throw 'Language was not preserved' }
    }
    Write-Output 'Installation and repeat installation passed.'
}
