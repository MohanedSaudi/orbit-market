resource "azurerm_redis_cache" "this" {
  name                          = "redis-orbit-${var.environment}-mena"
  location                      = var.location
  resource_group_name           = var.resource_group_name
  capacity                      = var.capacity
  family                        = "P"
  sku_name                      = "Premium"
  non_ssl_port_enabled          = false
  minimum_tls_version           = "1.2"
  public_network_access_enabled = false
  zones                         = ["1", "2", "3"]
  tags                          = var.tags

  redis_configuration {
    maxmemory_policy                        = "noeviction"
    active_directory_authentication_enabled = true
  }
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
