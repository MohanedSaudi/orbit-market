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
