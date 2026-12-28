output "app_deployments" {
  value = kubernetes_deployment_v1.apps
}

output "app_pdbs" {
  value = kubernetes_pod_disruption_budget_v1.apps
}

output "rabbitmq_statefulset" {
  value = kubernetes_stateful_set_v1.rabbitmq
}

output "bff_service_name" {
  value = kubernetes_service_v1.apps["bff"].metadata[0].name
}

output "bff_service" { value = kubernetes_service_v1.apps["bff"] }
output "secret_provider_classes" { value = kubernetes_manifest.kv_secrets }
output "keycloak_deployment" { value = kubernetes_deployment_v1.keycloak }
output "keycloak_realm_config_map" { value = kubernetes_config_map_v1.keycloak_realm }
