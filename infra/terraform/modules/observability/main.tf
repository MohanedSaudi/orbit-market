locals {
  # 99.95% SLO => error budget = 0.0005
  slo_rules = {
    checkout_availability_fast_burn = {
      alert       = "OrbitCheckoutAvailabilityFastBurn"
      severity    = 1
      for         = "PT2M"
      expression  = "(sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\",http_response_status_code=~\"5..\"}[5m])) / sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\"}[5m])) > (14.4 * 0.0005)) and (sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\",http_response_status_code=~\"5..\"}[1h])) / sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\"}[1h])) > (14.4 * 0.0005))"
      description = "Checkout 5xx error budget burn rate >= 14.4x (99.95% SLO)."
    }
    checkout_availability_slow_burn = {
      alert       = "OrbitCheckoutAvailabilitySlowBurn"
      severity    = 2
      for         = "PT15M"
      expression  = "(sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\",http_response_status_code=~\"5..\"}[30m])) / sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\"}[30m])) > (6 * 0.0005)) and (sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\",http_response_status_code=~\"5..\"}[6h])) / sum(rate(http_server_request_duration_seconds_count{http_route=~\"/api/v1/ordering/checkout.*\"}[6h])) > (6 * 0.0005))"
      description = "Checkout 5xx error budget burn rate >= 6x over 6h window."
    }
    login_availability_fast_burn = {
      alert       = "OrbitLoginAvailabilityFastBurn"
      severity    = 1
      for         = "PT2M"
      expression  = "(sum(rate(http_server_request_duration_seconds_count{http_route=~\"/bff/login.*\",http_response_status_code=~\"5..\"}[5m])) / sum(rate(http_server_request_duration_seconds_count{http_route=~\"/bff/login.*\"}[5m])) > (14.4 * 0.0005))"
      description = "Login 5xx error budget burn rate >= 14.4x (99.95% SLO)."
    }
    read_latency_p95_breach = {
      alert       = "OrbitReadLatencyP95Breach"
      severity    = 2
      for         = "PT5M"
      expression  = "histogram_quantile(0.95, sum(rate(http_server_request_duration_seconds_bucket{http_request_method=\"GET\"}[5m])) by (le)) > 0.15"
      description = "Catalog/read p95 latency exceeded 150ms SLO."
    }
    checkout_latency_p95_breach = {
      alert       = "OrbitCheckoutLatencyP95Breach"
      severity    = 2
      for         = "PT5M"
      expression  = "histogram_quantile(0.95, sum(rate(http_server_request_duration_seconds_bucket{http_route=~\"/api/v1/ordering/checkout.*\"}[5m])) by (le)) > 2.0"
      description = "Checkout p95 latency exceeded 2s SLO."
    }
    outbox_lag_high = {
      alert       = "OrbitOutboxLagHigh"
      severity    = 2
      for         = "PT5M"
      expression  = "max(orbit_outbox_oldest_pending_age_seconds) > 30"
      description = "Outbox oldest pending message exceeded 30s."
    }
    rabbitmq_dlq_non_zero = {
      alert       = "OrbitRabbitMqDlqNonZero"
      severity    = 2
      for         = "PT5M"
      expression  = "sum(rabbitmq_queue_messages_ready{queue=~\".*dlq.*\"}) > 0"
      description = "Dead-letter queue contains unprocessed messages."
    }
  }
}

resource "azurerm_log_analytics_workspace" "this" {
  name                = "log-orbit-${var.environment}-mena"
  location            = var.location
  resource_group_name = var.resource_group_name
  sku                 = var.log_analytics_workspace_sku
  retention_in_days   = 90
  tags                = var.tags
}

resource "azurerm_monitor_workspace" "prometheus" {
  name                = "amw-orbit-${var.environment}-mena"
  location            = var.location
  resource_group_name = var.resource_group_name
  tags                = var.tags
}

resource "azurerm_dashboard_grafana" "this" {
  name                              = "grafana-orbit-${var.environment}"
  resource_group_name               = var.resource_group_name
  location                          = var.location
  grafana_major_version             = "11"
  api_key_enabled                   = false
  deterministic_outbound_ip_enabled = false
  public_network_access_enabled     = false
  tags                              = var.tags

  identity {
    type = "SystemAssigned"
  }

  azure_monitor_workspace_integrations {
    resource_id = azurerm_monitor_workspace.prometheus.id
  }
}

resource "azurerm_monitor_action_group" "oncall" {
  name                = "ag-orbit-slo-${var.environment}"
  resource_group_name = var.resource_group_name
  short_name          = "orbit-slo"
  tags                = var.tags

  email_receiver {
    name          = "sre-oncall"
    email_address = var.alert_email_address
  }
}

resource "azurerm_monitor_alert_prometheus_rule_group" "slo" {
  name                = "orbit-slo-burn-rate-alerts"
  location            = var.location
  resource_group_name = var.resource_group_name
  cluster_name        = var.aks_cluster_name
  description         = "Orbit Market MENA SLO burn-rate, latency, outbox, and DLQ alerts"
  rule_group_enabled  = true
  interval            = "PT1M"
  scopes              = [azurerm_monitor_workspace.prometheus.id]
  tags                = var.tags

  dynamic "rule" {
    for_each = local.slo_rules
    content {
      alert      = rule.value.alert
      enabled    = true
      expression = rule.value.expression
      for        = rule.value.for
      severity   = rule.value.severity

      annotations = {
        description = rule.value.description
        slo_target  = "00-overview.md"
      }

      action {
        action_group_id = azurerm_monitor_action_group.oncall.id
      }
    }
  }
}
