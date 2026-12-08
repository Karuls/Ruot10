pipeline {
    agent any
    
    environment {
        // ”никальный тег дл€ каждого билда
        IMAGE_TAG = "flowershop-flowershop-server:${env.BUILD_ID}"
    }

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
            steps { 
                // —обираем образ с ”Ќ» јЋ№Ќџћ тегом (номером сборки) и с тегом latest
                bat "docker build -t ${IMAGE_TAG} -t flowershop-flowershop-server:latest ." 
            } 
        }
        stage('Deploy') { 
            steps { 
                // ќбновл€ем образ в Kubernetes на новый тег
                bat "kubectl set image deployment/flowershop-server server=${IMAGE_TAG}"
                bat "kubectl rollout status deployment/flowershop-server"
            } 
        }
    }
}