locals {
  development = var.environment == "development"
}

resource "azapi_resource" "database" {
  type      = "Microsoft.Sql/servers/databases@2025-01-01"
  parent_id = azurerm_mssql_server.database.id
  name      = var.database_name
  location  = var.location

  # The Azure schema describes minCapacity as an integer, but Azure accepts
  # fractional vCores such as 0.5 for serverless databases.
  schema_validation_enabled = false
  body = {
    sku = {
      name     = local.development ? "GP_S_Gen5_2" : "GP_Gen5_2"
      tier     = "GeneralPurpose"
      family   = "Gen5"
      capacity = 2
    }
    properties = merge(
      { requestedBackupStorageRedundancy = local.development ? "Local" : "Geo" },
      local.development ? { useFreeLimit = true } : {},
      local.development ? { freeLimitExhaustionBehavior = "AutoPause" } : {},
      local.development ? {
        autoPauseDelay = 60
        minCapacity    = 0.5
        maxSizeBytes   = 34359738368
      } : {}
    )
  }

  lifecycle {
    prevent_destroy = true
  }
}
