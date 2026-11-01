# Testing.Shared 패키지 자체 시험(EditMode)을 로컬 Unity 로 헤드리스 실행한다.
# 임시 프로젝트(%USERPROFILE%\.testing-shared-ci)를 만들어 이 폴더를 패키지로 연결하고 -runTests 를 돌린다.
# 사용: .\Tools~\run-package-tests.ps1 [-UnityVersion 6000.3.8f1] [-Out artifacts]
# 환경 변수 UNITY_EXE 로 Unity.exe 경로를 직접 지정할 수 있다.
# 종료 코드: 0 전부 통과, 2 일부 실패, 그 밖 = 실행 오류

param(
    [string]$UnityVersion = "6000.3.8f1",
    [string]$Out = "artifacts"
)

$ErrorActionPreference = "Stop"

$package = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

$unity = $env:UNITY_EXE
if (-not $unity) { $unity = "C:\Program Files\Unity\Hub\Editor\$UnityVersion\Editor\Unity.exe" }
if (-not (Test-Path -LiteralPath $unity)) {
    Write-Host "[오류] Unity.exe 를 찾을 수 없다: $unity"
    Write-Host "       UNITY_EXE 환경 변수에 전체 경로를 지정하거나 해당 버전을 설치한다."
    exit 10
}

# 같은 PC 에서 매번 새로 만들면 느리므로, 임시 프로젝트는 버전별로 한 번만 만들고 재사용한다.
$project = Join-Path $env:USERPROFILE (".testing-shared-ci\project-" + $UnityVersion)
New-Item -ItemType Directory -Force -Path (Join-Path $project "Packages") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $project "ProjectSettings") | Out-Null
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$outDir = (Resolve-Path $Out).Path

$noBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $project "ProjectSettings\ProjectVersion.txt"), "m_EditorVersion: $UnityVersion`n", $noBom)

# 패키지 폴더는 매번 같은 위치가 아닐 수 있으므로 매 실행마다 manifest 를 다시 쓴다.
$packageUrl = "file:" + ($package -replace "\\", "/")
$manifest = @"
{
  "dependencies": {
    "com.unity.test-framework": "1.6.0",
    "com.shlee.testing-shared": "$packageUrl"
  },
  "testables": [ "com.shlee.testing-shared" ]
}
"@
[System.IO.File]::WriteAllText((Join-Path $project "Packages\manifest.json"), $manifest, $noBom)

$xml = Join-Path $outDir "editmode.xml"
$log = Join-Path $outDir "editmode.log"
if (Test-Path -LiteralPath $xml) { Remove-Item -LiteralPath $xml -Force }

Write-Host "Unity   : $UnityVersion ($unity)"
Write-Host "Package : $package"
Write-Host "Project : $project"
Write-Host "EditMode 시험을 실행한다... (처음에는 가져오기 때문에 몇 분 걸린다)"

$arguments = @(
    "-batchmode", "-nographics",
    "-projectPath", "`"$project`"",
    "-runTests", "-testPlatform", "EditMode",
    "-testResults", "`"$xml`"",
    "-logFile", "`"$log`""
)
$process = Start-Process -FilePath $unity -ArgumentList $arguments -Wait -PassThru
$code = $process.ExitCode
Write-Host "Unity 종료 코드: $code (0 = 통과, 2 = 시험 실패)"

if (-not (Test-Path -LiteralPath $xml)) {
    Write-Host "[오류] 결과 XML 이 없다. 로그를 확인한다: $log"
    if ($code -eq 0) { $code = 1 }
    exit $code
}

Select-String -LiteralPath $xml -Pattern "<test-run " | Select-Object -First 1 | ForEach-Object { Write-Host $_.Line }
exit $code
