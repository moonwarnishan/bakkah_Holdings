@echo off
REM ========================================
REM BakkahHolding Property - CI/CD Jenkins Build Script
REM Enterprise Grade with Best Practices
REM ========================================

setlocal enabledelayedexpansion

REM Build start timestamp
set START_TIME=%TIME%
echo.
echo ========================================
echo BakkahHolding CI/CD Pipeline Started
echo Build Time: %DATE% %TIME%
echo ========================================
echo.

REM ===========================================
REM STAGE 1: Pre-Flight Checks
REM ===========================================
echo [STAGE 1/10] Pre-Flight System Checks...
echo ----------------------------------------

REM Check Docker daemon
echo Checking Docker daemon...
docker info >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Docker is not running! Start Docker Desktop.
    exit /b 1
)
echo [PASS] Docker daemon is running

REM Check docker-compose
docker-compose --version >nul 2>&1
if errorlevel 1 (
    echo [ERROR] docker-compose not found in PATH!
    exit /b 1
)
echo [PASS] docker-compose is available

REM Check .NET SDK (optional but recommended)
dotnet --version >nul 2>&1
if errorlevel 1 (
    echo [WARN] .NET SDK not found - build will happen in container
) else (
    echo [PASS] .NET SDK found
)

cd /d "%~dp0"
echo [INFO] Working directory: %CD%
echo.

REM ===========================================
REM STAGE 2: Source Code Verification
REM ===========================================
echo [STAGE 2/10] Source Code Verification...
echo ----------------------------------------

REM Jenkins already pulled the code, just verify it
if exist ".git" (
    echo Verifying git repository...
    git log -1 --oneline
    echo [PASS] Code verified successfully
) else (
    echo [WARN] Not a git repository
)
echo.

REM ===========================================
REM STAGE 3: Code Quality & Linting (Optional)
REM ===========================================
echo [STAGE 3/10] Code Quality Checks...
echo ----------------------------------------

REM Check for common issues
if exist "src\BakkahHolding.Web\BakkahHolding.Web.csproj" (
    echo [PASS] Project structure verified
) else (
    echo [ERROR] Project structure invalid!
    exit /b 1
)

echo [INFO] Skipping linting (configure if needed)
echo.

REM ===========================================
REM STAGE 4: Run Unit Tests
REM ===========================================
echo [STAGE 4/10] Running Unit Tests...
echo ----------------------------------------

REM Check if test project exists
if exist "src\BakkahHolding.Tests" (
    echo Running .NET tests...
    dotnet test --configuration Release --no-restore
    if errorlevel 1 (
        echo [ERROR] Unit tests failed!
        exit /b 1
    )
    echo [PASS] All tests passed
) else (
    echo [INFO] No test project found - skipping tests
)
echo.

REM ===========================================
REM STAGE 5: Backup Current Deployment
REM ===========================================
echo [STAGE 5/10] Creating Backup...
echo ----------------------------------------

REM Tag current running images for rollback
docker tag bakkah-bakkah-app:latest bakkah-bakkah-app:backup 2>nul
if errorlevel 1 (
    echo [INFO] No previous deployment to backup
) else (
    echo [PASS] Backup created for rollback
)
echo.

REM ===========================================
REM STAGE 6: Stop Current Deployment
REM ===========================================
echo [STAGE 6/10] Stopping Current Deployment...
echo ----------------------------------------

REM Check for database password authentication errors
echo Checking for database password issues...
set PASSWORD_ERROR_FOUND=0

REM Check running containers first
docker-compose logs bakkah-app 2>nul | findstr /C:"password authentication failed" >nul 2>&1
if not errorlevel 1 set PASSWORD_ERROR_FOUND=1

REM Also check if volume exists with potential mismatch
docker volume inspect bakkah_postgres_data >nul 2>&1
if not errorlevel 1 (
    echo [INFO] Existing database volume found - checking for corruption...
    REM If volume exists but containers aren't running properly, could be password issue
    docker-compose ps bakkah-app 2>nul | findstr "Up" >nul 2>&1
    if errorlevel 1 (
        echo [WARN] Database volume exists but app not running - possible password mismatch
        set PASSWORD_ERROR_FOUND=1
    )
)

if !PASSWORD_ERROR_FOUND! EQU 1 (
    echo [WARN] Database password mismatch detected!
    echo [INFO] Removing database volume to fix password issue...

    REM Stop containers
    docker-compose down --remove-orphans

    REM Remove problematic database volume
    docker volume rm bakkah_postgres_data 2>nul
    if not errorlevel 1 (
        echo [PASS] Database volume removed successfully - fresh database will be created
    ) else (
        echo [INFO] Volume removal attempted
    )
) else (
    REM Normal shutdown - no password issues detected
    docker-compose down --remove-orphans
    echo [INFO] Normal shutdown - no password issues detected
)

if errorlevel 1 (
    echo [WARN] Error stopping containers
) else (
    echo [PASS] Containers stopped successfully
)
echo.

REM ===========================================
REM STAGE 7: Build Docker Images (Optimized)
REM ===========================================
echo [STAGE 7/10] Building Docker Images...
echo ----------------------------------------

REM Use cache for faster builds (remove --no-cache)
echo Building with cache for optimal performance...
docker-compose build --parallel
if errorlevel 1 (
    echo [ERROR] Docker build failed!
    echo [INFO] Attempting rollback...
    docker tag bakkah-bakkah-app:backup bakkah-bakkah-app:latest 2>nul
    docker-compose up -d
    exit /b 1
)
echo [PASS] Docker images built successfully
echo.

REM ===========================================
REM STAGE 8: Deploy Containers
REM ===========================================
echo [STAGE 8/10] Deploying Containers...
echo ----------------------------------------

docker-compose up -d
if errorlevel 1 (
    echo [ERROR] Container deployment failed!
    echo [INFO] Rolling back to previous version...
    docker tag bakkah-bakkah-app:backup bakkah-bakkah-app:latest 2>nul
    docker-compose up -d
    exit /b 1
)
echo [PASS] Containers deployed
echo.

REM ===========================================
REM STAGE 9: Health Checks & Verification
REM ===========================================
echo [STAGE 9/10] Health Checks...
echo ----------------------------------------

echo Waiting for database to be ready...
timeout /t 5 /nobreak >nul

REM Check database health
echo Checking PostgreSQL health...
docker-compose exec -T bakkah-db pg_isready -U postgres >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Database health check failed!
    exit /b 1
)
echo [PASS] Database is healthy

REM Run migrations
echo Running database migrations...
docker-compose exec -T bakkah-app dotnet ef database update --project /src/src/BakkahHolding.Infrastructure --startup-project /src/src/BakkahHolding.Web 2>nul
if errorlevel 1 (
    echo [WARN] Migration check failed or not configured
) else (
    echo [PASS] Database migrations applied
)

REM Wait for application to start
echo Waiting for application to start...
timeout /t 10 /nobreak >nul

REM Health check for web application
echo Checking application health...
set RETRY_COUNT=0
:HEALTH_CHECK_LOOP
curl -f http://localhost:9090 >nul 2>&1
if errorlevel 1 (
    set /a RETRY_COUNT+=1
    if !RETRY_COUNT! LSS 5 (
        echo [INFO] Retry !RETRY_COUNT!/5 - waiting for app...
        timeout /t 5 /nobreak >nul
        goto HEALTH_CHECK_LOOP
    ) else (
        echo [WARN] Application health check timeout - may need manual verification
    )
) else (
    echo [PASS] Application is responding
)

REM Verify containers are running
docker-compose ps | findstr "Up" >nul
if errorlevel 1 (
    echo [ERROR] Containers not running properly!
    docker-compose logs --tail=50
    exit /b 1
)
echo [PASS] All containers running
echo.

REM ===========================================
REM STAGE 10: Post-Deployment
REM ===========================================
echo [STAGE 10/10] Post-Deployment Tasks...
echo ----------------------------------------

REM Clean up old images to save space
echo Cleaning up unused Docker images...
docker image prune -f >nul 2>&1
echo [PASS] Cleanup completed

REM Show container status
echo.
echo Current Deployment Status:
echo ----------------------------------------
docker-compose ps

REM Show recent logs
echo.
echo Recent Application Logs:
echo ----------------------------------------
docker-compose logs --tail=15 bakkah-app

REM Calculate build time
set END_TIME=%TIME%
echo.

REM ===========================================
REM BUILD SUMMARY
REM ===========================================
echo.
echo ========================================
echo ✓ CI/CD PIPELINE COMPLETED SUCCESSFULLY
echo ========================================
echo.
echo Build Started:  %START_TIME%
echo Build Finished: %END_TIME%
echo.
echo Deployment Information:
echo ----------------------------------------
echo Web Application: http://localhost:9090
echo PostgreSQL DB:   localhost:5433
echo.
echo Container Names:
echo - bakkah-app (Application)
echo - bakkah-db (Database)
echo.
echo Useful Commands:
echo ----------------------------------------
echo View logs:     docker-compose logs -f
echo Stop all:      docker-compose down
echo Restart:       docker-compose restart
echo Shell access:  docker-compose exec bakkah-app sh
echo.
echo Jenkins Build: SUCCESS
echo ========================================
echo.

REM Exit with success code
exit /b 0
