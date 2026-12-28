resource "azurerm_storage_account" "redis_backup" {
  name                            = "storbitredis${var.environment}01"
  resource_group_name             = var.resource_group_name
  location                        = var.location
  account_tier                    = "Standard"
  account_replication_type        = "ZRS"
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  public_network_access_enabled   = false
  allow_nested_items_to_be_public = false
  tags                            = var.tags
}
resource "azurerm_redis_cache" "this" {
  name                          = "redis-orbit-${var.environment}-mena"
  location                      = var.location
  resource_group_name           = var.resource_group_name
  capacity                      = var.capacity
  family                        = "P"
  sku_name                      = "Premium"
  replicas_per_primary          = 2
  non_ssl_port_enabled          = false
  minimum_tls_version           = "1.2"
  public_network_access_enabled = false
  zones                         = ["1", "2", "3"]
  tags                          = var.tags

  identity { type = "SystemAssigned" }

  redis_configuration {
    maxmemory_policy                        = "noeviction"
    active_directory_authentication_enabled = true
    rdb_backup_enabled                      = true
    rdb_backup_frequency                    = 60
    rdb_backup_max_snapshot_count           = 1
    data_persistence_authentication_method  = "ManagedIdentity"
    rdb_storage_connection_string           = "DefaultEndpointsProtocol=https;BlobEndpoint=${azurerm_storage_account.redis_backup.primary_blob_endpoint};AccountName=${azurerm_storage_account.redis_backup.name};"
  }
}

resource "azurerm_role_assignment" "redis_backup_blob" {
  scope                = azurerm_storage_account.redis_backup.id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = azurerm_redis_cache.this.identity[0].principal_id
}
resource "azurerm_private_endpoint" "redis" {
  name                = "pe-redis-orbit-${var.environment}"
  location            = var.location
  resource_group_name = var.resource_group_name
  subnet_id           = var.private_endpoint_subnet_id
  tags                = var.tags

  private_service_connection {
    name                           = "psc-redis-orbit-${var.environment}"
    private_connection_resource_id = azurerm_redis_cache.this.id
    is_manual_connection           = false
    subresource_names              = ["redisCache"]
  }

  private_dns_zone_group {
    name                 = "pdzg-redis"
    private_dns_zone_ids = [var.redis_private_dns_zone_id]
  }
}
