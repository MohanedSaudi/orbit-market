locals {
  node_pools = {
    workloads = {
      vm_size     = var.workload_vm_size
      min_count   = 3
      max_count   = 15
      node_labels = { "orbit.market/pool" = "workloads" }
      node_taints = []
    }
    messaging = {
      vm_size     = var.messaging_vm_size
      min_count   = 3
      max_count   = 6
      node_labels = { "orbit.market/pool" = "messaging" }
      node_taints = ["orbit.market/messaging=true:NoSchedule"]
    }
  }

  service_accounts = {
    app       = "system:serviceaccount:orbit-prod:orbit-workload-sa"
    messaging = "system:serviceaccount:orbit-messaging:rabbitmq-sa"
  }
}

resource "azurerm_container_registry" "this" {
  name                          = "crorbit${var.environment}mena01"
  resource_group_name           = var.resource_group_name
  location                      = var.location
  sku                           = "Premium"
  admin_enabled                 = false
  zone_redundancy_enabled       = true
  public_network_access_enabled = false
  tags                          = var.tags
}

resource "azurerm_user_assigned_identity" "aks_cp" {
  name                = "id-aks-cp-${var.environment}"
  location            = var.location
  resource_group_name = var.resource_group_name
  tags                = var.tags
}

resource "azurerm_user_assigned_identity" "aks_kubelet" {
  name                = "id-aks-kubelet-${var.environment}"
  location            = var.location
  resource_group_name = var.resource_group_name
  tags                = var.tags
}

resource "azurerm_role_assignment" "aks_cp_mio" {
  scope                = azurerm_user_assigned_identity.aks_kubelet.id
  role_definition_name = "Managed Identity Operator"
  principal_id         = azurerm_user_assigned_identity.aks_cp.principal_id
}

resource "azurerm_kubernetes_cluster" "this" {
  name                      = "aks-orbit-${var.environment}-mena"
  location                  = var.location
  resource_group_name       = var.resource_group_name
  dns_prefix                = "aks-orbit-${var.environment}"
  kubernetes_version        = var.kubernetes_version
  sku_tier                  = "Standard"
  oidc_issuer_enabled       = true
  workload_identity_enabled = true
  tags                      = var.tags

  default_node_pool {
    name                         = "system"
    vm_size                      = "Standard_D4ds_v5"
    vnet_subnet_id               = var.aks_subnet_id
    zones                        = ["1", "2", "3"]
    auto_scaling_enabled         = true
    min_count                    = 3
    max_count                    = 6
    only_critical_addons_enabled = true
    os_disk_type                 = "Managed"
  }

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.aks_cp.id]
  }

  kubelet_identity {
    client_id                 = azurerm_user_assigned_identity.aks_kubelet.client_id
    object_id                 = azurerm_user_assigned_identity.aks_kubelet.principal_id
    user_assigned_identity_id = azurerm_user_assigned_identity.aks_kubelet.id
  }

  key_vault_secrets_provider {
    secret_rotation_enabled  = true
    secret_rotation_interval = "2m"
  }

  monitor_metrics {}

  network_profile {
    network_plugin    = "azure"
    network_policy    = "azure"
    load_balancer_sku = "standard"
  }

  depends_on = [azurerm_role_assignment.aks_cp_mio]
}

resource "azurerm_kubernetes_cluster_node_pool" "pools" {
  for_each = local.node_pools

  name                  = each.key
  kubernetes_cluster_id = azurerm_kubernetes_cluster.this.id
  vm_size               = each.value.vm_size
  vnet_subnet_id        = var.aks_subnet_id
  zones                 = ["1", "2", "3"]
  auto_scaling_enabled  = true
  min_count             = each.value.min_count
  max_count             = each.value.max_count
  node_labels           = each.value.node_labels
  node_taints           = each.value.node_taints
  tags                  = var.tags
}

resource "azurerm_role_assignment" "aks_acr_pull" {
  scope                = azurerm_container_registry.this.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_user_assigned_identity.aks_kubelet.principal_id
}

resource "azurerm_federated_identity_credential" "workloads" {
  for_each = local.service_accounts

  name      = "fic-orbit-${each.key}-${var.environment}"
  parent_id = var.workload_identity_id
  audience  = ["api://AzureADTokenExchange"]
  issuer    = azurerm_kubernetes_cluster.this.oidc_issuer_url
  subject   = each.value
}
