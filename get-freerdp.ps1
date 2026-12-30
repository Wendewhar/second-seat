# Downloads what build-freerdp.cmd expects next to it: FreeRDP with freerdp.patch applied, OpenSSL and zlib.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$env:PATH += ";$env:ProgramFiles\7-Zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$conda = 'https://conda.anaconda.org/conda-forge/win-64'
$files = @(
    @{ url = 'https://github.com/FreeRDP/FreeRDP/releases/download/3.35.0/freerdp-3.35.0.zip'; sha256 = 'f5ba1e294b5a52c8704871713fc1bcdd8d32b0513f7c239becc9202c8bfd834a' }
    @{ url = "$conda/openssl-3.6.5-hf411b9b_0.conda"; sha256 = 'bc44625e0c6d83f3e02b5f6adc01e0e3ca7001d3d94e24959591a57f5a011b9a' }
    @{ url = "$conda/zlib-1.3.2-hfd05255_3.conda"; sha256 = '5a0b55df66ff07b4342e04967cef69f8bf348f6a0fb1cc1eca741c7b015dfe77' }
    @{ url = "$conda/libzlib-1.3.2-hfd05255_3.conda"; sha256 = '0629c2cc0404d3bb29d6baa7b4ba62da80797015e86de050db81ea5a07050527' }
)
$root = "$PSScriptRoot\freerdp"
if (Test-Path $root) { throw "$root already exists" }
$work = "$root\download"
'ssl\bin', 'ssl\include', 'ssl\lib', 'download' | ForEach-Object { New-Item -ItemType Directory -Force "$root\$_" | Out-Null }

foreach ($f in $files) {
    $to = "$work\$(Split-Path $f.url -Leaf)"
    Invoke-WebRequest $f.url -OutFile $to -UseBasicParsing
    if ((Get-FileHash $to -Algorithm SHA256).Hash -ne $f.sha256) { throw "$to is not the expected file" }
    if ($to -notlike '*.conda') { continue }
    $name = [IO.Path]::GetFileNameWithoutExtension($to); $dir = New-Item -ItemType Directory "$work\$name"
    [IO.Compression.ZipFile]::ExtractToDirectory($to, $dir)
    & 7z x "$dir\pkg-$name.tar.zst" "-o$dir" -y | Out-Null; if ($LASTEXITCODE) { throw "cannot unpack $name" }
    & 7z x "$dir\pkg-$name.tar" "-o$dir" -y | Out-Null; if ($LASTEXITCODE) { throw "cannot unpack $name" }
    Get-ChildItem $dir -Recurse -Include libcrypto-3-x64.dll, libssl-3-x64.dll, zlib.dll | Copy-Item -Destination "$root\ssl\bin"
    Get-ChildItem $dir -Recurse -Include libcrypto.lib, libssl.lib, zlib.lib | Copy-Item -Destination "$root\ssl\lib"
    Get-ChildItem "$dir\Library\include" -ErrorAction Ignore | Copy-Item -Destination "$root\ssl\include" -Recurse
}
[IO.Compression.ZipFile]::ExtractToDirectory("$work\freerdp-3.35.0.zip", $root)
# Inside a repository git skips paths it cannot place without saying so, hence the check.
$before = (Get-FileHash "$root\freerdp-3.35.0\libfreerdp\core\childsession.c").Hash
& git -C $PSScriptRoot apply --ignore-whitespace --directory=freerdp/freerdp-3.35.0 freerdp.patch; if ($LASTEXITCODE) { throw 'freerdp.patch does not apply' }
if ((Get-FileHash "$root\freerdp-3.35.0\libfreerdp\core\childsession.c").Hash -eq $before) { throw 'freerdp.patch changed nothing' }
Remove-Item $work -Recurse -Force
'READY'
