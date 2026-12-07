provider "azurerm" {
  features {
    key_vault {
      purge_soft_delete_on_destroy = false
    }
  }
}

provider "kubernetes" {
  host                   = try(module.aks_platform.kube_config.host, null)
  client_certificate     = try(base64decode(module.aks_platform.kube_config.client_certificate), null)
  client_key             = try(base64decode(module.aks_platform.kube_config.client_key), null)
  cluster_ca_certificate = try(base64decode(module.aks_platform.kube_config.cluster_ca_certificate), null)
}
