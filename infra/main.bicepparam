using './main.bicep'

param baseName = 'sitepages'
param location = 'eastus'
param embeddingModelName = 'text-embedding-3-large'
param embeddingModelVersion = '1'
param embeddingCapacity = 50
param searchSku = 'standard'

// Object id of your developer account or the app's identity (run: az ad signed-in-user show --query id -o tsv).
// Leave empty to skip data-plane role assignments.
param deployerPrincipalId = ''
param deployerPrincipalType = 'User'
