locals {
  tags = {
    project     = "orbit-market"
    environment = var.environment
    managed_by  = "terraform"
    dr_region   = var.dr_location
  }
}

resource "azurerm_resource_group" "prod" {
  name     = "rg-orbit-${var.environment}-mena"
  location = var.location
  tags     = local.tags
}

module "network" {
  source = "../../modules/network"

  environment         = var.environment
  location            = azurerm_resource_group.prod.location
  resource_group_name = azurerm_resource_group.prod.name
  tags                = local.tags
}

module "vault" {
  source = "../../modules/vault"

  environment                = var.environment
  location                   = azurerm_resource_group.prod.location
  resource_group_name        = azurerm_resource_group.prod.name
  private_endpoint_subnet_id = module.network.subnet_ids["private_endpoints"]
  vault_private_dns_zone_id  = module.network.private_dns_zone_ids["privatelink.vaultcore.azure.net"]
  tags                       = local.tags
}

module "postgres" {
  source = "../../modules/postgres"

  environment                    = var.environment
  location                       = azurerm_resource_group.prod.location
  resource_group_name            = azurerm_resource_group.prod.name
  postgres_version               = var.postgres_version
  backup_retention_days          = var.postgres_backup_retention
  delegated_subnet_id            = module.network.subnet_ids["postgres"]
  private_dns_zone_id            = module.network.private_dns_zone_ids["privatelink.postgres.database.azure.com"]
  workload_identity_principal_id = module.vault.workload_identity_principal_id
  tags                           = local.tags
}

module "redis" {
  source = "../../modules/redis"

  environment                = var.environment
  location                   = azurerm_resource_group.prod.location
  resource_group_name        = azurerm_resource_group.prod.name
  private_endpoint_subnet_id = module.network.subnet_ids["private_endpoints"]
  redis_private_dns_zone_id  = module.network.private_dns_zone_ids["privatelink.redis.cache.windows.net"]
  tags                       = local.tags
}

module "aks_platform" {
  source = "../../modules/aks-platform"

  environment          = var.environment
  location             = azurerm_resource_group.prod.location
  resource_group_name  = azurerm_resource_group.prod.name
  kubernetes_version   = var.aks_kubernetes_version
  aks_subnet_id        = module.network.subnet_ids["aks"]
  workload_identity_id = module.vault.workload_identity_id
  tags                 = local.tags
}

module "workloads" {
  source = "../../modules/workloads"

  container_registry_server   = var.container_registry_server
  api_image_tag               = var.api_image_tag
  worker_image_tag            = var.worker_image_tag
  bff_image_tag               = var.bff_image_tag
  keycloak_image              = var.keycloak_image
  rabbitmq_image              = var.rabbitmq_image
  workload_identity_client_id = module.vault.workload_identity_client_id
  key_vault_name              = module.vault.key_vault_name
  postgres_fqdn               = module.postgres.fqdn
  redis_hostname              = module.redis.hostname
  redis_ssl_port              = module.redis.ssl_port
  environment                 = var.environment
  tenant_id                   = module.vault.key_vault.tenant_id
  ingress_subnet_name         = module.network.subnet_names["ingress"]
  custom_domain_name          = var.custom_domain_name
}

module "edge_cdn" {
  source = "../../modules/edge-cdn"

  environment          = var.environment
  resource_group_name  = azurerm_resource_group.prod.name
  bff_origin_host_name = var.bff_origin_host_name
  custom_domain_name   = var.custom_domain_name
  tags                 = local.tags
  location             = azurerm_resource_group.prod.location

  bff_private_link_service_id = var.bff_private_link_service_id
}

module "observability" {
  source = "../../modules/observability"

  environment                 = var.environment
  location                    = azurerm_resource_group.prod.location
  resource_group_name         = azurerm_resource_group.prod.name
  aks_cluster_name            = module.aks_platform.cluster_name
  log_analytics_workspace_sku = var.log_analytics_workspace_sku
  alert_email_address         = var.alert_email_address
  tags                        = local.tags
}
