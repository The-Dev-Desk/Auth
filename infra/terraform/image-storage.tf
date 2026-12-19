resource "azurerm_storage_account" "images" {
  count                            = var.image_storage_enabled ? 1 : 0
  name                             = local.names.image_storage
  resource_group_name              = var.resource_group_name
  location                         = var.location
  account_tier                     = "Standard"
  account_replication_type         = "LRS"
  account_kind                     = "StorageV2"
  min_tls_version                  = "TLS1_2"
  https_traffic_only_enabled       = true
  allow_nested_items_to_be_public  = false
  shared_access_key_enabled        = false
  cross_tenant_replication_enabled = false
  public_network_access_enabled    = local.development

  blob_properties {
    delete_retention_policy {
      days = 7
    }
    container_delete_retention_policy {
      days = 7
    }
  }

  lifecycle {
    prevent_destroy = true

    precondition {
      condition     = can(regex("^[a-z0-9]{3,24}$", local.names.image_storage))
      error_message = "The image storage account name must contain 3-24 lowercase letters and digits."
    }
  }
}

resource "azurerm_storage_container" "images" {
  count                 = var.image_storage_enabled ? 1 : 0
  name                  = "images"
  storage_account_id    = azurerm_storage_account.images[0].id
  container_access_type = "private"
}

resource "azurerm_role_assignment" "image_storage_api" {
  count                = var.image_storage_enabled ? 1 : 0
  scope                = azurerm_storage_container.images[0].id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = azurerm_user_assigned_identity.runtime["api"].principal_id
}
