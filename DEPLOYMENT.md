# BakkahHolding Property - CI/CD Deployment Guide

Complete guide for deploying BakkahHolding Property using Docker and Jenkins CI/CD.

---

## 📋 Table of Contents

- [Prerequisites](#prerequisites)
- [Quick Start](#quick-start)
- [CI/CD Setup](#cicd-setup)
- [Configuration](#configuration)
- [Deployment Methods](#deployment-methods)
- [Health Checks](#health-checks)
- [Troubleshooting](#troubleshooting)
- [Best Practices](#best-practices)

---

## 🔧 Prerequisites

### Required Software

1. **Docker Desktop** (Windows/Mac/Linux)
   - Download: https://www.docker.com/products/docker-desktop
   - Version: Latest stable

2. **Docker Compose** (included with Docker Desktop)
   - Version: 3.8 or higher

3. **Jenkins** (for CI/CD)
   - Download: https://www.jenkins.io/download/
   - OR use Docker version: `docker run -p 8080:8080 jenkins/jenkins:lts`

4. **Git** (for version control)
   - Download: https://git-scm.com/downloads

### Optional

- **.NET 10.0 SDK** (for local development)
- **curl** (for health checks)

---

## 🚀 Quick Start

### 1. Clone Repository

```bash
git clone <your-repo-url>
cd BakkahHolding
```

### 2. Configure Environment

```bash
# Copy environment template
copy .env.example .env

# Edit .env and update values for your environment
notepad .env
```

### 3. Deploy Locally

```batch
# Start all services
docker-compose up -d

# Check status
docker-compose ps

# View logs
docker-compose logs -f
```

### 4. Verify Deployment

```batch
# Run health check
health-check.bat

# Or manually check
# Application: http://localhost:8080
# Database: localhost:5432
```

---

## 🔄 CI/CD Setup

### Method 1: Using jenkins-build.bat (Simple)

#### Jenkins Job Configuration

1. **Create New Job**
   - Job Type: Freestyle Project
   - Name: BakkahHolding-Deployment

2. **Source Code Management**
   - Select: Git
   - Repository URL: `<your-git-repo>`
   - Branch: `*/main`

3. **Build Triggers**
   - Poll SCM: `H/5 * * * *` (check every 5 minutes)
   - OR GitHub webhook trigger

4. **Build Steps**
   - Add: "Execute Windows batch command"
   - Command:
     ```batch
     cd BakkahHolding
     jenkins-build.bat
     ```

5. **Post-build Actions** (Optional)
   - Email notifications
   - Slack/Teams integration

#### What jenkins-build.bat Does:

✅ **10-Stage Professional CI/CD Pipeline:**

1. **Pre-Flight Checks** - Verify Docker, docker-compose, .NET SDK
2. **Source Code Update** - Git pull with commit tracking
3. **Code Quality** - Project structure validation
4. **Unit Tests** - Run .NET tests if available
5. **Backup** - Create rollback point
6. **Stop Services** - Gracefully stop current deployment
7. **Build Images** - Optimized parallel build with caching
8. **Deploy** - Start containers with health dependencies
9. **Health Checks** - Verify database, app, migrations
10. **Cleanup** - Remove unused images, show logs

### Method 2: Using Jenkinsfile (Advanced - Recommended)

#### Setup Declarative Pipeline

1. **Create Pipeline Job**
   - Job Type: Pipeline
   - Name: BakkahHolding-Pipeline

2. **Pipeline Configuration**
   - Definition: Pipeline script from SCM
   - SCM: Git
   - Repository URL: `<your-git-repo>`
   - Script Path: `Jenkinsfile`
   - Branch: `*/main`

3. **Save and Build**

#### Jenkinsfile Features:

- ✅ Declarative pipeline syntax
- ✅ Automatic rollback on failure
- ✅ Parallel execution where possible
- ✅ Detailed stage-by-stage reporting
- ✅ Post-build notifications
- ✅ Build artifact archiving
- ✅ Integration with Jenkins plugins

---

## ⚙️ Configuration

### Port Configuration

If your server already uses default ports, update `docker-compose.yml`:

```yaml
# Application ports (line 36-37)
ports:
  - "9090:8080"  # Change 9090 to available port
  - "9091:8081"

# Database port (line 17)
ports:
  - "5433:5432"  # Change 5433 to available port
```

### Environment Variables

Edit `.env` file:

```bash
# Application
APP_HTTP_PORT=8080        # External port
ASPNETCORE_ENVIRONMENT=Production

# Database
DB_EXTERNAL_PORT=5432     # External port
DB_NAME=bakkah
DB_USER=postgres
DB_PASSWORD=your-secure-password  # CHANGE THIS!
```

### Database Configuration

**Connection String** (automatically constructed):

```
Host=bakkah-db;Port=5432;Database=bakkah;Username=postgres;Password=postgres
```

Update in `docker-compose.yml` line 29:

```yaml
environment:
  - ConnectionStrings__DefaultConnection=Host=bakkah-db;Port=5432;Database=bakkah;Username=postgres;Password=YOUR_PASSWORD
```

---

## 📦 Deployment Methods

### Manual Deployment

```batch
# Full deployment
docker-compose up -d

# Rebuild and deploy
docker-compose up -d --build

# View logs
docker-compose logs -f bakkah-app

# Stop services
docker-compose down

# Stop and remove volumes (CAUTION: deletes data)
docker-compose down -v
```

### CI/CD Deployment

```batch
# Run Jenkins build script
jenkins-build.bat

# Check health after deployment
health-check.bat
```

### Production Deployment Checklist

- [ ] Update `.env` with production values
- [ ] Change default database password
- [ ] Configure port mappings
- [ ] Review security settings
- [ ] Set up SSL/TLS certificates (if needed)
- [ ] Configure backup strategy
- [ ] Set up monitoring
- [ ] Test rollback procedure

---

## 🏥 Health Checks

### Automated Health Check

```batch
# Run comprehensive health check
health-check.bat
```

**Checks Performed:**

1. ✅ Docker service status
2. ✅ Container running status
3. ✅ PostgreSQL health
4. ✅ Application HTTP response
5. ✅ Resource usage (CPU, Memory)
6. ✅ Network connectivity
7. ✅ Volume status
8. ✅ Recent error logs

### Manual Health Checks

```batch
# Check containers
docker-compose ps

# Check application
curl http://localhost:8080

# Check database
docker-compose exec bakkah-db pg_isready -U postgres

# Check logs
docker-compose logs --tail=50 bakkah-app

# Check resource usage
docker stats
```

---

## 🔧 Troubleshooting

### Common Issues

#### 1. Port Already in Use

**Error:** `Bind for 0.0.0.0:8080 failed: port is already allocated`

**Solution:**
```yaml
# Change port in docker-compose.yml
ports:
  - "9090:8080"  # Use different external port
```

#### 2. Database Connection Failed

**Check:**
```batch
# Verify database is running
docker-compose ps

# Check database logs
docker-compose logs bakkah-db

# Test connection
docker-compose exec bakkah-db psql -U postgres -d bakkah
```

#### 3. Application Not Starting

**Debug:**
```batch
# Check application logs
docker-compose logs bakkah-app

# Check for errors
docker-compose logs bakkah-app | findstr "error"

# Restart services
docker-compose restart bakkah-app
```

#### 4. Build Fails in Jenkins

**Check:**
- Docker is running
- Git credentials configured
- Sufficient disk space
- Jenkins has Docker permissions

**Solution:**
```batch
# Manual build test
cd BakkahHolding
docker-compose build

# Check Jenkins console output for specific error
```

#### 5. Migration Errors

**Solution:**
```batch
# Manual migration
docker-compose exec bakkah-app dotnet ef database update --project /src/src/BakkahHolding.Infrastructure --startup-project /src/src/BakkahHolding.Web

# Reset database (CAUTION: deletes all data)
docker-compose down -v
docker-compose up -d
```

### Rollback Procedure

#### Manual Rollback

```batch
# If deployment fails, rollback to backup
docker tag bakkah-bakkah-app:backup bakkah-bakkah-app:latest
docker-compose up -d
```

#### Jenkins Automatic Rollback

The Jenkinsfile includes automatic rollback on failure. Check Jenkins console output for rollback status.

---

## ✅ Best Practices

### Security

1. **Change Default Passwords**
   ```bash
   # Update in .env
   DB_PASSWORD=your-strong-password-here
   ```

2. **Use Secrets Management**
   - Don't commit `.env` to version control
   - Use Jenkins credentials plugin
   - Consider Docker secrets for production

3. **Enable HTTPS**
   - Configure SSL certificates
   - Update ASPNETCORE_URLS to use https

### Performance

1. **Build Caching**
   ```batch
   # Enabled by default in jenkins-build.bat
   # Only use --no-cache for clean builds
   docker-compose build --no-cache
   ```

2. **Resource Limits**
   ```yaml
   # Add to docker-compose.yml services
   deploy:
     resources:
       limits:
         cpus: '2.0'
         memory: 2G
   ```

3. **Database Optimization**
   - Regular vacuum operations
   - Index optimization
   - Connection pooling

### Monitoring

1. **Log Management**
   ```batch
   # Rotate logs
   docker-compose logs --tail=1000 > logs/app-$(date +%Y%m%d).log
   ```

2. **Health Monitoring**
   ```batch
   # Schedule health-check.bat in Windows Task Scheduler
   # Run every 5 minutes
   ```

3. **Resource Monitoring**
   ```batch
   # Monitor container resources
   docker stats
   ```

### Backup Strategy

1. **Database Backups**
   ```batch
   # Backup database
   docker-compose exec bakkah-db pg_dump -U postgres bakkah > backup-$(date +%Y%m%d).sql

   # Restore database
   docker-compose exec -T bakkah-db psql -U postgres bakkah < backup-20240418.sql
   ```

2. **Volume Backups**
   ```batch
   # Backup Docker volumes
   docker run --rm -v bakkah_postgres_data:/data -v %CD%:/backup alpine tar czf /backup/postgres-data-backup.tar.gz /data
   ```

---

## 📞 Support & Contact

### Useful Commands Reference

```batch
# Start services
docker-compose up -d

# Stop services
docker-compose down

# View logs
docker-compose logs -f

# Restart services
docker-compose restart

# Rebuild
docker-compose up -d --build

# Execute commands in container
docker-compose exec bakkah-app bash

# Database shell
docker-compose exec bakkah-db psql -U postgres

# Health check
health-check.bat

# Full deployment
jenkins-build.bat
```

### File Structure

```
BakkahHolding/
├── src/                          # Application source code
├── Dockerfile                    # Docker build instructions
├── docker-compose.yml            # Service orchestration
├── .dockerignore                 # Docker build exclusions
├── jenkins-build.bat             # CI/CD build script
├── Jenkinsfile                   # Declarative pipeline
├── health-check.bat              # Health verification script
├── .env.example                  # Environment template
├── .env                          # Your configuration (git-ignored)
└── DEPLOYMENT.md                 # This file
```

---

## 📝 Version History

- **v1.0** - Initial CI/CD setup with Docker and Jenkins
  - Multi-stage Docker build
  - PostgreSQL database integration
  - 10-stage CI/CD pipeline
  - Automated health checks
  - Rollback capability

---

**Ready to Deploy!** 🚀

For questions or issues, check troubleshooting section or contact your DevOps team.

## Security and data notes (review round 1)

- `Security:KeysPath`: put the Data Protection key ring outside the deployable folder (and back it up). On Windows the keys are encrypted with DPAPI (`Security:ProtectKeysWithDpapi`, default true). Losing the ring makes the stored SSLCommerz store password unreadable until an admin re-enters it.
- `Security:EnableCsp` now defaults to true. Set it to false only if a third-party pixel must run without the policy.
- `Business:TimeZone` (default `Asia/Dhaka`): due dates, late fees, reminders and monthly rent invoices use the calendar date in this zone.
- A database created by the old, squashed migration history is detected at start-up and the app reports a clear error. In Development you can set `Database:ResetLegacyDatabaseOnStartup=true` to recreate it (all data is lost); elsewhere create a fresh database.
- Newsletter e-mails carry a signed unsubscribe link (`/api/newsletterapi/unsubscribe?token=...`).
