// Provisions Azure AI Foundry (AI Services) with an embedding deployment and Azure AI Search.
// Both services use a system-assigned managed identity and local auth (keys) is disabled.
//
// Deploy:
//   az group create -n <rg> -l <location>
//   az deployment group create -g <rg> -f infra/main.bicep -p infra/main.bicepparam

targetScope = 'resourceGroup'

@description('Base name used to derive resource names. Lowercase letters and numbers.')
@minLength(3)
@maxLength(20)
param baseName string

@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Name of the embedding model to deploy.')
param embeddingModelName string = 'text-embedding-3-large'

@description('Version of the embedding model to deploy.')
param embeddingModelVersion string = '1'

@description('Capacity (in thousands of tokens per minute) for the embedding deployment.')
param embeddingCapacity int = 50

@description('SKU for the Azure AI Search service.')
@allowed([
  'basic'
  'standard'
  'standard2'
  'standard3'
])
param searchSku string = 'standard'

@description('Object id of a user or service principal to grant data-plane access for local development. Leave empty to skip.')
param deployerPrincipalId string = ''

@description('Principal type for the deployer role assignments.')
@allowed([
  'User'
  'ServicePrincipal'
  'Group'
])
param deployerPrincipalType string = 'User'

var suffix = uniqueString(resourceGroup().id, baseName)
var foundryName = toLower('${baseName}ai${suffix}')
var searchName = toLower('${baseName}search${suffix}')

// Built-in role definition ids.
var cognitiveServicesOpenAIUserRoleId = '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd'
var searchIndexDataContributorRoleId = '8ebe5a00-799e-43f5-93ac-243d3dce84a7'
var searchServiceContributorRoleId = '7ca78c08-252a-4471-8644-bb5ff32d4ba0'

// ---------------------------------------------------------------------------
// Azure AI Foundry (AI Services) account + embedding deployment
// ---------------------------------------------------------------------------
resource foundry 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: foundryName
  location: location
  kind: 'AIServices'
  sku: {
    name: 'S0'
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    // Custom subdomain is required for Microsoft Entra (AAD) token authentication.
    customSubDomainName: foundryName
    // Enforce managed identity / Entra auth only; disable API keys.
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
  }
}

resource embeddingDeployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: foundry
  name: embeddingModelName
  sku: {
    name: 'Standard'
    capacity: embeddingCapacity
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: embeddingModelName
      version: embeddingModelVersion
    }
  }
}

// ---------------------------------------------------------------------------
// Azure AI Search service
// ---------------------------------------------------------------------------
resource search 'Microsoft.Search/searchServices@2024-06-01-preview' = {
  name: searchName
  location: location
  sku: {
    name: searchSku
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    replicaCount: 1
    partitionCount: 1
    hostingMode: 'default'
    semanticSearch: 'standard'
    publicNetworkAccess: 'enabled'
    // Enforce Entra (RBAC) auth only; disable API keys.
    disableLocalAuth: true
  }
}

// ---------------------------------------------------------------------------
// Role assignments
// ---------------------------------------------------------------------------

// Allow the Search managed identity to call the embedding model (integrated vectorization).
resource searchToFoundry 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundry.id, search.id, cognitiveServicesOpenAIUserRoleId)
  scope: foundry
  properties: {
    principalId: search.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', cognitiveServicesOpenAIUserRoleId)
  }
}

// Grant the deployer (developer / app identity) data-plane access for local runs.
resource deployerOpenAI 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(deployerPrincipalId)) {
  name: guid(foundry.id, deployerPrincipalId, cognitiveServicesOpenAIUserRoleId)
  scope: foundry
  properties: {
    principalId: deployerPrincipalId
    principalType: deployerPrincipalType
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', cognitiveServicesOpenAIUserRoleId)
  }
}

resource deployerSearchData 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(deployerPrincipalId)) {
  name: guid(search.id, deployerPrincipalId, searchIndexDataContributorRoleId)
  scope: search
  properties: {
    principalId: deployerPrincipalId
    principalType: deployerPrincipalType
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', searchIndexDataContributorRoleId)
  }
}

resource deployerSearchService 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(deployerPrincipalId)) {
  name: guid(search.id, deployerPrincipalId, searchServiceContributorRoleId)
  scope: search
  properties: {
    principalId: deployerPrincipalId
    principalType: deployerPrincipalType
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', searchServiceContributorRoleId)
  }
}

// ---------------------------------------------------------------------------
// Outputs (map directly to the app's appsettings.json)
// ---------------------------------------------------------------------------
output azureOpenAIEndpoint string = foundry.properties.endpoint
output embeddingDeploymentName string = embeddingDeployment.name
output searchEndpoint string = 'https://${search.name}.search.windows.net'
output foundryName string = foundry.name
output searchName string = search.name
