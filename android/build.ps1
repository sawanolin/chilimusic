param([string]$OutDir, [switch]$Emulator)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$work=Join-Path $root '.local/android'
if (!$OutDir){$OutDir=Join-Path $root 'release/1.4.6'}
$pkg=Join-Path $work ('build-'+[guid]::NewGuid().ToString('N').Substring(0,8))
$files=Join-Path $pkg 'files'
$classes=Join-Path $pkg 'classes'
$assets=Join-Path $pkg 'assets'
New-Item -ItemType Directory -Path $pkg,$files,$classes,$OutDir,(Join-Path $assets 'web') -Force|Out-Null
function Assert-ChiliTool { if($LASTEXITCODE -ne 0){throw "Android build failed ($LASTEXITCODE)"} }
function Get-ChiliDependency($relative,$url,$hash,$folder){
    $file=Join-Path $work $relative
    if(!(Test-Path -LiteralPath $file)){
        curl.exe -fsSL --retry 2 -o $file $url
        Assert-ChiliTool
    }
    if((Get-FileHash -LiteralPath $file).Hash -ne $hash){throw "Unexpected digest for $relative"}
    if($folder -and !(Test-Path -LiteralPath (Join-Path $work $folder))){
        Expand-Archive -LiteralPath $file -DestinationPath (Join-Path $work $folder)
    }
}
Get-ChiliDependency platform-35_r02.zip https://dl.google.com/android/repository/platform-35_r02.zip 0988CACAD01B38A18A47BAC14A0695F246BC76C1B06C0EEB8EB0DC825AB0C8E0 platform
Get-ChiliDependency build-tools_r35_windows.zip https://dl.google.com/android/repository/build-tools_r35_windows.zip 5753C679A1B90BCF6FBC9945A2CE39DFB9E74F1DF0831A1E1866AE5B594326F0 tools
Get-ChiliDependency vlc.zip https://repo.maven.apache.org/maven2/org/videolan/android/libvlc-all/3.6.5/libvlc-all-3.6.5.aar 6A15A1F7ACD0738A31ACCE0C7E5EB6F5F340B62E6B64D8F83DF547DA56A44B47 vlc
Get-ChiliDependency core-3.5.3.jar https://repo.maven.apache.org/maven2/com/google/zxing/core/3.5.3/core-3.5.3.jar 8D8064C1636FDAEF7189DD9055C7D59950A8940A12F2293956446EC3C109FD82
Get-ChiliDependency Apache-2.0.txt https://www.apache.org/licenses/LICENSE-2.0.txt CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30
$tools=Join-Path $work 'tools/android-15'
$android=Join-Path $work 'platform/android-35/android.jar'
$zxing=Join-Path $work 'core-3.5.3.jar'
$vlc=Join-Path $work 'vlc/classes.jar'
$res=Join-Path $pkg res
Copy-Item -LiteralPath (Join-Path $PSScriptRoot res) -Destination $res -Recurse
Copy-Item -LiteralPath (Join-Path $root 'src/Resources/chilimusic.png') -Destination (Join-Path $res 'drawable/chili.png')
foreach($file in 'index.html','app.js','style.css','pool.js','pool.css'){
    Copy-Item -LiteralPath (Join-Path $root "src/RemoteWeb/$file") -Destination (Join-Path $assets web)
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot NOTICE.txt),(Join-Path $root LICENSE.txt),(Join-Path $work Apache-2.0.txt) -Destination $assets
Copy-Item -LiteralPath (Join-Path $root 'licenses/TagLibSharp-LGPL-2.1.txt') -Destination (Join-Path $assets 'LGPL-2.1.txt')
& "$tools/aapt2.exe" compile --dir $res -o "$pkg/res.zip"
Assert-ChiliTool
& "$tools/aapt2.exe" link -I $android --manifest "$PSScriptRoot/AndroidManifest.xml" --java "$pkg/gen" -o "$pkg/raw.apk" "$pkg/res.zip"
Assert-ChiliTool
$sources=(Get-ChildItem -LiteralPath "$pkg/gen","$PSScriptRoot/src" -Recurse -File -Filter *.java).FullName
javac -encoding UTF-8 --release 8 -cp "$android;$zxing;$vlc" -d $classes @sources
Assert-ChiliTool
jar cf "$pkg/code.jar" -C $classes .
Assert-ChiliTool
java -cp "$tools/lib/d8.jar" com.android.tools.r8.D8 --min-api 26 --lib $android --output $files "$pkg/code.jar" $zxing $vlc
Assert-ChiliTool
$abis=if($Emulator){@('x86_64')}else{@('arm64-v8a','armeabi-v7a','x86_64')}
foreach($abi in $abis){
    $lib=Join-Path $files "lib/$abi"
    New-Item -ItemType Directory -Path $lib -Force|Out-Null
    Copy-Item -LiteralPath (Join-Path $work "vlc/jni/$abi/libvlcjni.so"),(Join-Path $work "vlc/jni/$abi/libvlc.so"),(Join-Path $work "vlc/jni/$abi/libc++_shared.so") -Destination $lib
}
jar uf "$pkg/raw.apk" -C $files . -C $pkg assets
Assert-ChiliTool
if ('assets/web/index.html' -notin (jar tf "$pkg/raw.apk")){throw 'Missing app assets'}
& "$tools/zipalign.exe" -P 16 -f 4 "$pkg/raw.apk" "$pkg/aligned.apk"
Assert-ChiliTool
$keyDir=Join-Path $root '.local/android-signing'
New-Item -Path $keyDir -ItemType Directory -Force|Out-Null
$key=Join-Path $keyDir 'chilimusic.p12'
$pass=Join-Path $keyDir 'store.pass'
if(!(Test-Path -LiteralPath $key)){
    if(Test-Path -LiteralPath $pass){throw 'Missing Android keystore'}
    [IO.File]::WriteAllText($pass,([guid]::NewGuid().ToString('N')+[guid]::NewGuid().ToString('N')),[Text.Encoding]::ASCII)
    keytool -genkeypair -storetype PKCS12 -keystore $key -storepass:file $pass -alias chili -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=ChiliMusic Android'
    Assert-ChiliTool
}
$name=if($Emulator){'test.apk'}else{'chilimusic-1.4.6-android.apk'}
$apk=Join-Path $OutDir $name
java -jar "$tools/lib/apksigner.jar" sign --ks $key --ks-pass "file:$pass" --v4-signing-enabled false --out $apk "$pkg/aligned.apk"
Assert-ChiliTool
java -jar "$tools/lib/apksigner.jar" verify --verbose $apk
Assert-ChiliTool
Write-Output $pkg
Get-FileHash -LiteralPath $apk | Format-List
