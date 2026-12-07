pipeline {
    agent any
    stages {
        stage('Checkout') { 
            steps { checkout scm } 
        }
        stage('Restore') { 
            steps { bat 'dotnet restore FlowerShop.sln' } 
        }
        stage('Build') { 
            steps { bat 'dotnet build FlowerShop.sln -c Release --no-restore' } 
        }
        stage('Test') { 
            steps { bat 'dotnet test FlowerShop.sln -c Release --no-build' } 
        }
        stage('Package') { 
            steps { bat 'docker build -t flowershop-flowershop-server:latest .' } 
        }
        stage('Deploy') { 
            steps { 
                bat 'kubectl set image deployment/flowershop-server server=flowershop-flowershop-server:latest' 
                bat 'kubectl rollout status deployment/flowershop-server'
            } 
        }
    }
}