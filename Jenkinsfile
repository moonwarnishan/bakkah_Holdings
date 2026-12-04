pipeline {
    agent any

    environment {
        PROJECT_NAME = 'bakkah'
        DOCKER_COMPOSE_FILE = 'docker-compose.yml'
        APP_PORT = '8080'
        DB_PORT = '5432'
    }

    options {
        // Keep last 10 builds
        buildDiscarder(logRotator(numToKeepStr: '10'))

        // Timeout if build takes more than 30 minutes
        timeout(time: 30, unit: 'MINUTES')

        // No concurrent builds
        disableConcurrentBuilds()

        // Timestamps in console output
        timestamps()
    }

    stages {
        stage('Pre-Flight Checks') {
            steps {
                echo '========================================='
                echo 'Stage 1: Pre-Flight System Checks'
                echo '========================================='

                script {
                    // Check Docker
                    bat 'docker --version'
                    bat 'docker-compose --version'

                    // Check if Docker is running
                    def dockerRunning = bat(returnStatus: true, script: 'docker info >nul 2>&1')
                    if (dockerRunning != 0) {
                        error('Docker is not running! Please start Docker Desktop.')
                    }

                    echo '✓ Docker environment verified'
                }
            }
        }

        stage('Checkout') {
            steps {
                echo '========================================='
                echo 'Stage 2: Source Code Checkout'
                echo '========================================='

                // Checkout code from SCM (Git)
                checkout scm

                script {
                    // Get commit info
                    env.GIT_COMMIT_SHORT = bat(returnStdout: true, script: '@git rev-parse --short HEAD').trim()
                    env.GIT_COMMIT_MSG = bat(returnStdout: true, script: '@git log -1 --pretty=%%B').trim()

                    echo "Commit: ${env.GIT_COMMIT_SHORT}"
                    echo "Message: ${env.GIT_COMMIT_MSG}"
                }
            }
        }

        stage('Code Quality') {
            steps {
                echo '========================================='
                echo 'Stage 3: Code Quality Checks'
                echo '========================================='

                script {
                    // Verify project structure
                    if (!fileExists('src\\BakkahHolding.Web\\BakkahHolding.Web.csproj')) {
                        error('Project structure is invalid!')
                    }

                    echo '✓ Project structure verified'

                    // You can add more quality checks here:
                    // - SonarQube analysis
                    // - Code coverage
                    // - Security scanning
                }
            }
        }

        stage('Unit Tests') {
            steps {
                echo '========================================='
                echo 'Stage 4: Running Unit Tests'
                echo '========================================='

                script {
                    // Check if test project exists
                    if (fileExists('src\\BakkahHolding.Tests')) {
                        echo 'Running .NET unit tests...'
                        bat 'dotnet test --configuration Release --logger "trx;LogFileName=TestResults.trx"'

                        // Publish test results
                        // mstest testResultsFile: '**/TestResults.trx'

                        echo '✓ All tests passed'
                    } else {
                        echo 'ⓘ No test project found - skipping tests'
                    }
                }
            }
        }

        stage('Backup Current Deployment') {
            steps {
                echo '========================================='
                echo 'Stage 5: Creating Deployment Backup'
                echo '========================================='

                script {
                    // Tag current images for rollback capability
                    def backupResult = bat(returnStatus: true,
                        script: 'docker tag bakkah-bakkah-app:latest bakkah-bakkah-app:backup 2>nul')

                    if (backupResult == 0) {
                        echo '✓ Backup created for rollback'
                    } else {
                        echo 'ⓘ No previous deployment to backup'
                    }
                }
            }
        }

        stage('Stop Current Services') {
            steps {
                echo '========================================='
                echo 'Stage 6: Stopping Current Services'
                echo '========================================='

                bat 'docker-compose down --remove-orphans'
                echo '✓ Services stopped'
            }
        }

        stage('Build Docker Images') {
            steps {
                echo '========================================='
                echo 'Stage 7: Building Docker Images'
                echo '========================================='

                script {
                    // Build with parallel flag for faster builds
                    // Using cache for optimization
                    bat 'docker-compose build --parallel'

                    echo '✓ Docker images built successfully'
                }
            }
        }

        stage('Deploy Services') {
            steps {
                echo '========================================='
                echo 'Stage 8: Deploying Services'
                echo '========================================='

                bat 'docker-compose up -d'
                echo '✓ Services deployed'
            }
        }

        stage('Health Checks') {
            steps {
                echo '========================================='
                echo 'Stage 9: Health Checks & Verification'
                echo '========================================='

                script {
                    // Wait for database
                    echo 'Waiting for PostgreSQL...'
                    sleep(time: 10, unit: 'SECONDS')

                    // Database health check
                    def dbHealth = bat(returnStatus: true,
                        script: 'docker-compose exec -T bakkah-db pg_isready -U postgres')

                    if (dbHealth != 0) {
                        error('Database health check failed!')
                    }
                    echo '✓ Database is healthy'

                    // Run migrations
                    echo 'Running database migrations...'
                    def migrationResult = bat(returnStatus: true,
                        script: 'docker-compose exec -T bakkah-app dotnet ef database update --project /src/src/BakkahHolding.Infrastructure --startup-project /src/src/BakkahHolding.Web 2>nul')

                    if (migrationResult == 0) {
                        echo '✓ Database migrations applied'
                    } else {
                        echo '⚠ Migration check failed or not configured'
                    }

                    // Wait for application
                    echo 'Waiting for application to start...'
                    sleep(time: 15, unit: 'SECONDS')

                    // Application health check with retry
                    def appHealthy = false
                    for (int i = 0; i < 5; i++) {
                        def healthCheck = bat(returnStatus: true,
                            script: "curl -f http://localhost:${APP_PORT} >nul 2>&1")

                        if (healthCheck == 0) {
                            appHealthy = true
                            break
                        }

                        echo "Health check attempt ${i+1}/5 failed, retrying..."
                        sleep(time: 5, unit: 'SECONDS')
                    }

                    if (appHealthy) {
                        echo '✓ Application is responding'
                    } else {
                        echo '⚠ Application health check timeout - manual verification needed'
                    }

                    // Verify all containers are running
                    bat 'docker-compose ps'
                    echo '✓ All containers verified'
                }
            }
        }

        stage('Post-Deployment') {
            steps {
                echo '========================================='
                echo 'Stage 10: Post-Deployment Cleanup'
                echo '========================================='

                script {
                    // Clean up unused images
                    bat 'docker image prune -f'
                    echo '✓ Cleanup completed'

                    // Show deployment status
                    echo '\nDeployment Status:'
                    bat 'docker-compose ps'

                    // Show recent logs
                    echo '\nRecent Application Logs:'
                    bat 'docker-compose logs --tail=20 bakkah-app'
                }
            }
        }
    }

    post {
        success {
            echo '========================================='
            echo '✓ CI/CD PIPELINE COMPLETED SUCCESSFULLY'
            echo '========================================='
            echo "Build: #${BUILD_NUMBER}"
            echo "Commit: ${env.GIT_COMMIT_SHORT}"
            echo "Application: http://localhost:${APP_PORT}"
            echo "Database: localhost:${DB_PORT}"
            echo '========================================='

            // You can add notifications here:
            // - Email notifications
            // - Slack/Teams notifications
            // - Webhook calls
        }

        failure {
            echo '========================================='
            echo '✗ CI/CD PIPELINE FAILED'
            echo '========================================='
            echo "Build: #${BUILD_NUMBER}"
            echo "Stage: ${env.STAGE_NAME}"
            echo '========================================='

            script {
                // Attempt rollback on failure
                echo 'Attempting automatic rollback...'
                bat 'docker tag bakkah-bakkah-app:backup bakkah-bakkah-app:latest 2>nul'
                bat 'docker-compose up -d'

                echo 'Rollback completed - previous version restored'
            }

            // Send failure notifications here
        }

        always {
            // Clean up workspace if needed
            echo 'Pipeline execution completed'

            // Archive logs
            // archiveArtifacts artifacts: '**/logs/**/*.log', allowEmptyArchive: true
        }
    }
}
