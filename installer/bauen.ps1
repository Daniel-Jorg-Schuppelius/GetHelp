#requires -Version 7
<#
.SYNOPSIS
    Baut ausgabe\Installer\GetHelp-Setup-<Version>.exe, für das Release ausgabe\Release\GetHelp-Setup-<Version>.exe. Benötigt das .NET 10 SDK und Inno Setup 6.
.PARAMETER Version
    Sonst gilt die Version aus dem Client-Projekt.
.PARAMETER IsccPath
    Pfad zur ISCC.exe, falls Inno Setup nicht am üblichen Ort liegt.
.PARAMETER Zertifikat
    Fingerabdruck des Signaturzertifikats im Speicher des Benutzers. Voreingestellt ist dasselbe wie bei DataSend und DataClean.
.PARAMETER OhneVorgaben
    Für das öffentliche Release: baut Server, Telefon und Betreuer nicht ein. Der Installer sucht oder fragt sie dann.
    Er landet in einem eigenen Ordner, damit nie der mit den eigenen Vorgaben hochgeladen wird.
.PARAMETER OhneSignatur
    Nur zum Ausprobieren, etwa auf einem Rechner ohne den Signaturschlüssel.
#>
param(
    [string]$Version,
    [string]$IsccPath,
    [string]$Zertifikat = '4E7966E84B52B39CEE5F07A9E4AF5DC159CD6A1B',
    [switch]$OhneVorgaben,
    [switch]$OhneSignatur
)

$ErrorActionPreference = 'Stop'
$wurzel = Split-Path $PSScriptRoot
$sendHelp = Join-Path (Split-Path $wurzel) 'SendHelp'
$projekt = Join-Path $wurzel 'src\GetHelp.Client\GetHelp.Client.csproj'
if (-not $Version) { $Version = ([xml](Get-Content $projekt -Raw)).SelectSingleNode('//Version').InnerText }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Ungültige Version '$Version'. Erwartet wird die Form 1.0.0." }

$iscc = @(
    $IsccPath
    (Get-Command ISCC.exe -ErrorAction Ignore).Source
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 fehlt. Bitte installieren oder -IsccPath angeben.' }

if (-not $OhneSignatur) {
    if (-not (Test-Path "Cert:\CurrentUser\My\$Zertifikat")) { throw "Das Signaturzertifikat $Zertifikat fehlt. Zum Ausprobieren: -OhneSignatur." }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction Ignore |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty FullName
    if (-not $signtool) { throw 'signtool.exe aus dem Windows SDK fehlt.' }
    # Mit Zeitstempel bleibt die Signatur gültig, auch wenn das Zertifikat abgelaufen ist.
    $signieren = 'sign', '/q', '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256', '/d', 'GetHelp', '/sha1', $Zertifikat
}

$vorgaben = @{ Server = ''; Telefon = ''; Betreuer = '' }
if (-not $OhneVorgaben) {
    $datei = Join-Path $PSScriptRoot 'vorgaben.json'
    if (-not (Test-Path $datei)) { throw 'installer\vorgaben.json fehlt. Bitte vorgaben.beispiel.json kopieren und ausfüllen oder mit -OhneVorgaben bauen.' }
    $vorgaben = Get-Content $datei -Raw | ConvertFrom-Json
    foreach ($feld in 'Server', 'Telefon', 'Betreuer') {
        if (-not $vorgaben.$feld) { throw "In installer\vorgaben.json fehlt $feld." }
    }
    if ($vorgaben.Server -notlike 'https://*') { throw 'Der Server muss mit https:// beginnen.' }
}

$ordner = if ($OhneVorgaben) { 'Release' } else { 'Installer' }
$bau = Join-Path ([IO.Path]::GetTempPath()) "gethelp-installer-$([guid]::NewGuid().ToString('n'))"
try {
    # Unkomprimiert und ohne Auspacken nach TEMP: So startet der Client bei der Anmeldung schneller.
    dotnet publish $projekt -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none "-p:Version=$Version" -o $bau --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Der Client ließ sich nicht bauen.' }
    $innoSignatur = @()
    if (-not $OhneSignatur) {
        & $signtool @signieren (Join-Path $bau 'GetHelp.exe')
        if ($LASTEXITCODE -ne 0) { throw 'Der Client ließ sich nicht signieren.' }
        # $q und $f ersetzt Inno Setup durch Anführungszeichen und Dateinamen.
        $innoSignatur = '/DSignieren', "/Ssignatur=`$q$signtool`$q $signieren `$f"
    }
    # Reines ASCII, damit der Installer den Text unverändert übernehmen kann.
    [ordered]@{ Server = $vorgaben.Server; Telefon = $vorgaben.Telefon; Betreuer = $vorgaben.Betreuer } |
        ConvertTo-Json -EscapeHandling EscapeNonAscii | Set-Content (Join-Path $bau 'vorgaben.json') -Encoding ascii
    & $iscc "/DAppVersion=$Version" "/DBuildDir=$bau" "/DSendHelp=$sendHelp" "/DOrdner=$ordner" @innoSignatur /Qp (Join-Path $PSScriptRoot 'GetHelp.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup ist gescheitert.' }
} finally {
    if (Test-Path $bau) { Remove-Item $bau -Recurse -Force }
}
$ergebnis = Get-Item (Join-Path $wurzel "ausgabe\$ordner\GetHelp-Setup-$Version.exe")
$signatur = Get-AuthenticodeSignature $ergebnis
if (-not $OhneSignatur -and ($signatur.SignerCertificate.Thumbprint -ne $Zertifikat -or -not $signatur.TimeStamperCertificate)) {
    throw 'Der Installer trägt nicht die erwartete Signatur mit Zeitstempel.'
}
$ergebnis | Select-Object FullName, Length, @{ n = 'Signiert von'; e = { $signatur.SignerCertificate.Subject } }
