output "frontdoor_endpoint_hostname" {
  value = module.edge_cdn.endpoint_hostname
}

output "aks_cluster_name" {
  value = module.aks_platform.cluster_name
}

output "postgres_fqdn" {
  value = module.postgres.fqdn
}

output "redis_hostname" {
  value = module.redis.hostname
}

output "key_vault_name" {
  value = module.vault.key_vault_name
}

output "grafana_endpoint" {
  value = module.observability.grafana_endpoint
}
