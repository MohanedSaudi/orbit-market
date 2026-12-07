mock_provider "azurerm" {
  mock_data "azurerm_client_config" {
    defaults = {
      tenant_id       = "00000000-0000-0000-0000-000000000000"
      subscription_id = "00000000-0000-0000-0000-000000000000"
    }
  }
  mock_resource "azurerm_kubernetes_cluster" {
    defaults = {
      kubelet_identity = [{
        object_id                 = "00000000-0000-0000-0000-000000000001"
        client_id                 = "00000000-0000-0000-0000-000000000002"
        user_assigned_identity_id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id"
      }]
    }
  }
  mock_resource "azurerm_user_assigned_identity" {
    defaults = {
      principal_id = "00000000-0000-0000-0000-000000000003"
      client_id    = "00000000-0000-0000-0000-000000000004"
    }
  }
}
mock_provider "kubernetes" {}

variables {
  environment                 = "prod"
  location                    = "uaenorth"
  dr_location                 = "qatarcentral"
  postgres_version            = "18"
  postgres_backup_retention   = 35
  aks_kubernetes_version      = "1.31"
  container_registry_server   = "orbitprodacr.azurecr.io"
  api_image_tag               = "1.0.0"
  worker_image_tag            = "1.0.0"
  bff_image_tag               = "1.0.0"
  keycloak_image              = "quay.io/keycloak/keycloak:26.1.0"
  rabbitmq_image              = "rabbitmq:4.0-management-alpine"
  custom_domain_name          = "orbitmarket.example"
  log_analytics_workspace_sku = "PerGB2018"
}

run "verify_zero_downtime_and_data_ha_policies" {
  command = plan

  # 1. Zero-downtime rolling updates & PDBs for Api, Worker, Bff
  assert {
    condition = alltrue([
      for k, d in module.workloads.app_deployments :
      d.spec[0].strategy[0].type == "RollingUpdate" &&
      d.spec[0].strategy[0].rolling_update[0].max_unavailable == "0" &&
      tonumber(d.spec[0].strategy[0].rolling_update[0].max_surge) >= 1
    ])
    error_message = "Api, Worker, and Bff must use RollingUpdate with max_unavailable = 0 and max_surge >= 1."
  }

  assert {
    condition = alltrue([
      for k, p in module.workloads.app_pdbs :
      tonumber(p.spec[0].min_available) >= 1
    ])
    error_message = "All app workloads must have PodDisruptionBudget min_available >= 1."
  }

  # 2. PostgreSQL 18 HA + geo-redundant PITR + Hangfire orbit_jobs DB
  assert {
    condition     = module.postgres.server.version == "18"
    error_message = "PostgreSQL Flexible Server must target version 18."
  }

  assert {
    condition     = module.postgres.server.high_availability[0].mode == "ZoneRedundant"
    error_message = "PostgreSQL must enable ZoneRedundant HA."
  }

  assert {
    condition     = module.postgres.server.geo_redundant_backup_enabled == true && module.postgres.server.backup_retention_days >= 7
    error_message = "PostgreSQL must enable geo-redundant PITR backups (>= 7 days retention)."
  }

  assert {
    condition     = module.postgres.server.public_network_access_enabled == false
    error_message = "PostgreSQL must disable public network access."
  }

  assert {
    condition     = contains(keys(module.postgres.databases), "orbit_jobs")
    error_message = "Dedicated Hangfire database orbit_jobs must be provisioned."
  }

  # 3. Redis HA + TLS 1.2+ + private access
  assert {
    condition     = module.redis.cache.sku_name == "Premium" && module.redis.cache.minimum_tls_version == "1.2" && module.redis.cache.public_network_access_enabled == false
    error_message = "Redis must be Premium HA with TLS 1.2+ and no public network access."
  }

  # 4. RabbitMQ 3-node quorum cluster
  assert {
    condition     = tonumber(module.workloads.rabbitmq_statefulset.spec[0].replicas) == 3
    error_message = "RabbitMQ quorum cluster must run 3 replicas across zones."
  }

  # 5. Azure Key Vault RBAC + purge protection
  assert {
    condition     = module.vault.key_vault.rbac_authorization_enabled == true && module.vault.key_vault.purge_protection_enabled == true
    error_message = "Key Vault must enforce RBAC authorization and purge protection."
  }

  # 6. Azure Front Door Premium (Cairo PoP + WAF)
  assert {
    condition     = module.edge_cdn.frontdoor_profile.sku_name == "Premium_AzureFrontDoor"
    error_message = "Front Door must use Premium_AzureFrontDoor SKU for Private Link + WAF + Cairo PoP."
  }

  # 7. SLO burn-rate Prometheus rules exist
  assert {
    condition     = length(module.observability.slo_rule_group.rule) >= 4
    error_message = "Observability must define multi-window SLO burn-rate and latency alert rules."
  }
}
