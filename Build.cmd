@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "fishingCompiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%fishingCompiler%" set "fishingCompiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%fishingCompiler%" /nologo /warnaserror+ /optimize+ /langversion:5 /codepage:65001 /target:winexe /platform:anycpu "/out:Fishing observer.exe" /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
  /resource:FishBite.569816.pattern /resource:FishBite.569285.pattern /resource:FishBite.568970.pattern /resource:FishBite.569044.pattern ^
  FishingObserver.cs FishingTestLog.cs KeyTimingPreview.cs FishingVision.cs FishingCycle.cs FishingWindows.cs FishingPlayback.cs FishingSound.cs SoundPattern.cs SplashReference.cs CueAuditWave.cs
set "fishingResult=%errorlevel%"
popd
exit /b %fishingResult%
