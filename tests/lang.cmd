@echo off
setlocal
cd /d "%~dp0..\src" || exit /b 1
set "lang="
for %%f in (lang\*.txt) do call set "lang=%%lang%% /resource:%%f,%%~nxf"
set "test=%TEMP%\seat-lang-%RANDOM%-%RANDOM%.exe"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /out:"%test%" %lang% Lang.cs ..\tests\LangTests.cs || exit /b 1
"%test%" .
set "result=%errorlevel%"
del "%test%"
exit /b %result%
