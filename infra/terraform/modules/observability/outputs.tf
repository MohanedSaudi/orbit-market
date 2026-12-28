output "slo_rule_group" {
  value = azurerm_monitor_alert_prometheus_rule_group.slo
}

output "prometheus_workspace_id" {
  value = azurerm_monitor_workspace.prometheus.id
}

output "grafana" { value = azurerm_dashboard_grafana.this }

output "grafana_endpoint" {
  value = azurerm_dashboard_grafana.this.endpoint
}
