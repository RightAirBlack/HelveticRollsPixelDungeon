param([string]$TemplateZip)

$ErrorActionPreference = 'Stop'
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot '.build_version') -Raw).Trim()
if (-not $TemplateZip) {
    $TemplateZip = Join-Path $env:APPDATA "Godot/export_templates/$version/android_source.zip"
}

# 只恢复 Gradle 依赖，不解压整个模板，以免覆盖定制的 Activity。
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $TemplateZip).Path)
try {
    foreach ($variant in 'debug', 'release') {
        $name = "libs/$variant/godot-lib.template_$variant.aar"
        $entry = $archive.GetEntry($name)
        if (-not $entry) { throw "Missing $name in $TemplateZip." }
        $output = Join-Path $PSScriptRoot "build/$name"
        if (Test-Path -LiteralPath $output) {
            if ((Get-Item -LiteralPath $output).Length -ne $entry.Length) {
                throw "Existing library differs in size. Verify the template version before replacing $output."
            }
            continue
        }
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $output)
        Write-Output "Restored $name"
    }
} finally {
    $archive.Dispose()
}
