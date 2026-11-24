@echo off
rem Flock Display launcher.
rem Restarts Flock Display when it exits with a non-zero code (a crash or a forced kill).
rem Stops when it exits with code 0 (the Escape key).
rem Arguments are passed to the first launch only, so a restart always resumes from the checkpoint.
rem A restart gets the arguments in the FLOCK_RESTART_ARGS environment variable, which is normally not set.

setlocal
cd /d "%~dp0"
set "ARGS=%*"

:run
start "" /wait "FlockDisplay.exe" %ARGS%
set "CODE=%ERRORLEVEL%"
if "%CODE%"=="0" goto done

echo %DATE% %TIME% exit code %CODE%, restarting>> "run.log"
set "ARGS=%FLOCK_RESTART_ARGS%"
timeout /t 5 /nobreak >nul
goto run

:done
endlocal
