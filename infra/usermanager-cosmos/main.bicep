targetScope = 'resourceGroup'

@minLength(3)
@maxLength(44)
param accountName string
param location string
param subnetResourceId string
param actionGroupResourceId string
@minLength(1)
param runtimePrincipalIds array

var databaseName = 'user-manager'
var containerName = 'state'

resource account 'Microsoft.DocumentDB/databaseAccounts@2025-04-15' = {
  name: accountName
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    enableFreeTier: true
    disableLocalAuth: true
    enableAutomaticFailover: false
    enableMultipleWriteLocations: false
    publicNetworkAccess: 'Enabled'
    isVirtualNetworkFilterEnabled: true
    virtualNetworkRules: [
      {
        id: subnetResourceId
        ignoreMissingVNetServiceEndpoint: false
      }
    ]
    consistencyPolicy: {
      defaultConsistencyLevel: 'Strong'
    }
    locations: [
      {
        locationName: location
        failoverPriority: 0
        isZoneRedundant: false
      }
    ]
    capacity: {
      totalThroughputLimit: 1000
    }
    backupPolicy: {
      type: 'Periodic'
      periodicModeProperties: {
        backupIntervalInMinutes: 240
        backupRetentionIntervalInHours: 8
        backupStorageRedundancy: 'Local'
      }
    }
  }
}

resource database 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2025-04-15' = {
  parent: account
  name: databaseName
  properties: {
    resource: { id: databaseName }
    options: { throughput: 1000 }
  }
}

resource state 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2025-04-15' = {
  parent: database
  name: containerName
  properties: {
    resource: {
      id: containerName
      partitionKey: {
        paths: ['/pk']
        kind: 'Hash'
        version: 2
      }
      defaultTtl: -1
      indexingPolicy: {
        automatic: true
        indexingMode: 'consistent'
        excludedPaths: [{ path: '/*' }]
        includedPaths: [
          for path in [
            '/pk/?'
            '/id/?'
            '/type/?'
            '/value/userId/?'
            '/value/createdAt/?'
            '/value/id/?'
            '/value/revokedAt/?'
            '/value/acceptedAt/?'
            '/value/expiresAt/?'
            '/value/claimedAt/?'
            '/value/role/?'
            '/value/status/?'
            '/value/lastLoginAt/?'
            '/value/nextAttemptAt/?'
            '/applicantKey/?'
            '/value/kind/?'
            '/value/version/?'
            '/value/actedAt/?'
            '/value/source/?'
            '/value/operationId/?'
            '/value/actorIdKind/?'
            '/value/isOperationReceipt/?'
            '/value/targetUserId/?'
            '/value/action/?'
            '/value/detail/?'
            '/value/beforeState/?'
            '/value/afterState/?'
            '/value/desiredVersion/?'
          ]: { path: path }
        ]
        compositeIndexes: [
          [
            { path: '/value/createdAt', order: 'descending' }
            { path: '/value/userId', order: 'ascending' }
          ]
          [
            { path: '/value/createdAt', order: 'descending' }
            { path: '/value/id', order: 'ascending' }
          ]
          [
            { path: '/value/nextAttemptAt', order: 'ascending' }
            { path: '/value/userId', order: 'ascending' }
          ]
        ]
      }
    }
  }
}

// SDK の点読み、クエリ、同一コンテナ内の更新とストアドプロシージャ実行を許可する。
resource deadlineProcedure 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/storedProcedures@2024-11-15' = {
  parent: state
  name: 'commit-before'
  properties: {
    resource: {
      id: 'commit-before'
      body: loadTextContent('commit-before.js')
    }
    options: {}
  }
}

resource runtimeRole 'Microsoft.DocumentDB/databaseAccounts/sqlRoleDefinitions@2025-04-15' = {
  parent: account
  name: guid(account.id, 'usermanager-runtime')
  properties: {
    roleName: 'UserManager runtime'
    type: 'CustomRole'
    assignableScopes: [account.id]
    permissions: [{
      dataActions: [
        'Microsoft.DocumentDB/databaseAccounts/readMetadata'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/executeQuery'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/readChangeFeed'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/executeStoredProcedure'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/items/create'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/items/read'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/items/replace'
        'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers/items/delete'
      ]
    }]
  }
}

resource runtimeAssignments 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2025-04-15' = [
  for principalId in runtimePrincipalIds: {
    parent: account
    name: guid(account.id, runtimeRole.id, state.id, principalId)
    properties: {
      roleDefinitionId: runtimeRole.id
      principalId: principalId
      scope: '${account.id}/dbs/${databaseName}/colls/${containerName}'
    }
  }
]

var alerts = [
  {
    suffix: 'ru-per-minute'
    metric: 'TotalRequestUnits'
    aggregation: 'Total'
    threshold: 48000
    window: 'PT1M'
    dimensions: []
  }
  {
    suffix: 'allocated-ru-percent'
    metric: 'NormalizedRUConsumption'
    aggregation: 'Maximum'
    threshold: 80
    window: 'PT5M'
    dimensions: []
  }
  {
    suffix: 'partition-bytes'
    metric: 'PhysicalPartitionSizeInfo'
    aggregation: 'Maximum'
    threshold: 20000000000
    window: 'PT15M'
    dimensions: []
  }
  {
    suffix: 'requests-429'
    metric: 'TotalRequests'
    aggregation: 'Count'
    threshold: 1
    window: 'PT5M'
    dimensions: [{
      name: 'StatusCode'
      operator: 'Include'
      values: ['429']
    }]
  }
]

resource metricAlerts 'Microsoft.Insights/metricAlerts@2018-03-01' = [
  for alert in alerts: {
    name: '${accountName}-${alert.suffix}'
    location: 'global'
    properties: {
      scopes: [account.id]
      severity: 2
      enabled: true
      evaluationFrequency: 'PT1M'
      windowSize: alert.window
      autoMitigate: true
      criteria: {
        'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
        allOf: [{
          name: alert.suffix
          criterionType: 'StaticThresholdCriterion'
          metricNamespace: 'Microsoft.DocumentDB/databaseAccounts'
          metricName: alert.metric
          operator: 'GreaterThanOrEqual'
          timeAggregation: alert.aggregation
          threshold: alert.threshold
          dimensions: alert.dimensions
        }]
      }
      actions: [{ actionGroupId: actionGroupResourceId }]
    }
  }
]

output cosmosEndpoint string = account.properties.documentEndpoint
