@echo off
chcp 65001 >nul
cd /d "%~dp0"

echo ============================================
echo   DesktopFence - Push to GitHub
echo ============================================
echo.

REM ---- Step 1: check if a remote is configured ----
git remote get-url origin >nul 2>&1
if errorlevel 1 (
    echo [INFO] No GitHub remote found. Let's set it up.
    echo.
    echo Open this URL in your browser to create a PUBLIC repo named "DesktopFence":
    echo   https://github.com/new
    echo   - Repository name: DesktopFence
    echo   - Choose Public
    echo   - DO NOT add README / license / gitignore (we already have them)
    echo   - Click "Create repository"
    echo.
    set /p GHUSER="Enter your GitHub username: "
    if "%GHUSER%"=="" (echo [ERROR] Username cannot be empty. & pause & exit /b 1)
    echo.
    echo Adding remote: https://github.com/%GHUSER%/DesktopFence.git
    git remote add origin "https://github.com/%GHUSER%/DesktopFence.git"
    echo.
)

REM ---- Step 2: push ----
echo [INFO] Pushing code to GitHub...
echo        If a browser window pops up, please sign in to GitHub.
echo.
git push -u origin main
if errorlevel 1 (
    echo.
    echo [FAILED] Push did not succeed. Common causes:
    echo   1. Network cannot reach github.com from this machine
    echo   2. Repo name / username mismatch
    echo   3. Did not sign in when the browser window popped up
    echo.
    echo You can also try the manual steps in the README.
) else (
    echo.
    echo [SUCCESS] Your code is now on GitHub!
    echo   https://github.com/%GHUSER%/DesktopFence
)
echo.
pause
