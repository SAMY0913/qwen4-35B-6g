$ErrorActionPreference="Stop"
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot "../.."))
$out=Join-Path $root "应用/桌面"
$tmp=Join-Path $root "work/desktop"
New-Item -ItemType Directory -Force -Path $out,$tmp | Out-Null
$ver="1.0.3537.50"
$hash="5EA526BBD728ADDA0DA4D31219267E96460494A427E4894C4E09D9F320F4B9AA"
$lib=$out
if (!(Test-Path "$out/Microsoft.Web.WebView2.Core.dll") -or !(Test-Path "$out/Microsoft.Web.WebView2.WinForms.dll") -or !(Test-Path "$out/WebView2Loader.dll")) {
if (!(Test-Path "$tmp/web.zip")) {
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$ver/microsoft.web.webview2.$ver.nupkg" -OutFile "$tmp/web.zip"
}
if ((Get-FileHash "$tmp/web.zip").Hash -ne $hash){throw "WebView2 SDK SHA-256 校验失败"}
Expand-Archive -LiteralPath "$tmp/web.zip" -DestinationPath "$tmp/sdk" -Force
$lib="$tmp/sdk/lib/net462"
Copy-Item -LiteralPath "$lib/Microsoft.Web.WebView2.Core.dll","$lib/Microsoft.Web.WebView2.WinForms.dll","$tmp/sdk/runtimes/win-x64/native/WebView2Loader.dll","$tmp/sdk/LICENSE.txt","$tmp/sdk/NOTICE.txt","$PSScriptRoot/LICENSE-qwen.txt" -Destination $out -Force
}
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/win32icon:$PSScriptRoot\app.ico" "/resource:$PSScriptRoot\界面.template,desk.html" "/resource:$PSScriptRoot/Card.js,card.js" "/resource:$PSScriptRoot/Context.html,context.html" "/resource:$PSScriptRoot/Context.css,context.css" "/resource:$PSScriptRoot/Context.js,context.js" "/resource:$PSScriptRoot/Documents.js,docs.js" "/resource:$PSScriptRoot/Documents.css,docs.css" "/resource:$PSScriptRoot/Documents.html,docs.html" "/resource:$PSScriptRoot/Recall.js,recall.js" "/resource:$PSScriptRoot/Setup.js,setup.js" "/resource:$PSScriptRoot/Theme.css,studio.css" "/resource:$PSScriptRoot/Appearance.js,appearance.js" "/resource:$PSScriptRoot/AutoRoute.js,autoroute.js" "/resource:$PSScriptRoot/WebQuery.js,webquery.js" "/resource:$PSScriptRoot/SearchPolicy.js,searchpolicy.js" "/resource:$PSScriptRoot/Appearance.css,appearance.css" "/resource:$PSScriptRoot/Appearance.html,appearance.html" "/resource:$PSScriptRoot/card.bin,card.bin" "/resource:$PSScriptRoot/CUDA-LICENSE.txt,cuda.txt" "/out:$root/Qwen4-2060.exe" "/reference:$out/Microsoft.Web.WebView2.Core.dll" "/reference:$out/Microsoft.Web.WebView2.WinForms.dll" /reference:System.IO.Compression.dll /reference:System.Net.Http.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.Drawing.dll "$PSScriptRoot\Desk.cs" "$PSScriptRoot\DocBridge.cs" "$PSScriptRoot\ContextStore.cs" "$PSScriptRoot\DocumentExport.cs" "$PSScriptRoot\DocumentImport.cs" "$PSScriptRoot\DocumentVault.cs" "$PSScriptRoot\CudaSetup.cs" "$PSScriptRoot\ModelSetup.cs" "$PSScriptRoot\Lookup.cs" "$PSScriptRoot\ExaLookup.cs" "$PSScriptRoot\TiagoLookup.cs"
if ($LASTEXITCODE -ne 0){throw "桌面构建失败"}
Get-FileHash "$root/Qwen4-2060.exe"



