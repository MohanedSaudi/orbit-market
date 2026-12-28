resource "azurerm_cdn_frontdoor_profile" "this" {
  name                = "afd-orbit-${var.environment}-mena"
  resource_group_name = var.resource_group_name
  sku_name            = "Premium_AzureFrontDoor"
  tags                = var.tags
}

resource "azurerm_cdn_frontdoor_endpoint" "storefront" {
  name                     = "fde-orbit-${var.environment}"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.this.id
  tags                     = var.tags
}

resource "azurerm_cdn_frontdoor_origin_group" "bff" {
  name                     = "og-orbit-bff"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.this.id
  session_affinity_enabled = false

  load_balancing {
    sample_size                 = 4
    successful_samples_required = 3
  }

  health_probe {
    path                = "/health/ready"
    request_type        = "HEAD"
    protocol            = "Https"
    interval_in_seconds = 15
  }
}

resource "azurerm_cdn_frontdoor_origin" "bff" {
  name                           = "origin-orbit-bff"
  cdn_frontdoor_origin_group_id  = azurerm_cdn_frontdoor_origin_group.bff.id
  enabled                        = true
  certificate_name_check_enabled = true
  host_name                      = var.bff_origin_host_name
  origin_host_header             = var.custom_domain_name
  http_port                      = 80
  https_port                     = 443
  priority                       = 1
  weight                         = 1000

  dynamic "private_link" {
    for_each = var.bff_private_link_service_id == null ? [] : [var.bff_private_link_service_id]
    content {
      location               = var.location
      private_link_target_id = private_link.value
      request_message        = "Orbit Front Door Private Link to internal BFF"
    }
  }
}

resource "azurerm_cdn_frontdoor_rule_set" "cairo_cache" {
  name                     = "rsOrbitCairoCache"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.this.id
}

resource "azurerm_cdn_frontdoor_rule" "bypass_dynamic" {
  name                      = "BypassAuthCheckoutApi"
  cdn_frontdoor_rule_set_id = azurerm_cdn_frontdoor_rule_set.cairo_cache.id
  order                     = 1
  behavior_on_match         = "Continue"

  conditions {
    url_path_condition {
      operator     = "BeginsWith"
      match_values = ["/api/", "/auth/", "/bff/", "/checkout/"]
      transforms   = ["Lowercase"]
    }
  }

  actions {
    route_configuration_override_action {
      cache_behavior = "Disabled"
    }
    response_header_action {
      header_action = "Overwrite"
      header_name   = "Strict-Transport-Security"
      value         = "max-age=63072000; includeSubDomains; preload"
    }
  }
}

resource "azurerm_cdn_frontdoor_route" "storefront" {
  name                          = "route-orbit-storefront"
  cdn_frontdoor_endpoint_id     = azurerm_cdn_frontdoor_endpoint.storefront.id
  cdn_frontdoor_origin_group_id = azurerm_cdn_frontdoor_origin_group.bff.id
  cdn_frontdoor_origin_ids      = [azurerm_cdn_frontdoor_origin.bff.id]
  cdn_frontdoor_rule_set_ids    = [azurerm_cdn_frontdoor_rule_set.cairo_cache.id]
  supported_protocols           = ["Http", "Https"]
  patterns_to_match             = ["/*"]
  forwarding_protocol           = "HttpsOnly"
  https_redirect_enabled        = true
  link_to_default_domain        = true

  cache {
    query_string_caching_behavior = "UseQueryString"
    compression_enabled           = true
    content_types_to_compress     = ["text/html", "text/css", "application/javascript", "application/json"]
  }
}

resource "azurerm_cdn_frontdoor_firewall_policy" "this" {
  name                = "wafOrbit${title(var.environment)}"
  resource_group_name = var.resource_group_name
  sku_name            = "Premium_AzureFrontDoor"
  enabled             = true
  mode                = "Prevention"
  tags                = var.tags

  managed_rule {
    type    = "Microsoft_DefaultRuleSet"
    version = "2.1"
    action  = "Block"
  }

  custom_rule {
    name                           = "RateLimitSensitivePaths"
    enabled                        = true
    priority                       = 100
    rate_limit_duration_in_minutes = 1
    rate_limit_threshold           = 60
    type                           = "RateLimitRule"
    action                         = "Block"

    match_condition {
      match_variable     = "RequestUri"
      operator           = "Contains"
      negation_condition = false
      match_values       = ["/api/v1/ordering/checkout", "/bff/login", "/bff/register", "/otp/"]
      transforms         = ["Lowercase"]
    }
  }
}

resource "azurerm_cdn_frontdoor_security_policy" "this" {
  name                     = "secpol-orbit-${var.environment}"
  cdn_frontdoor_profile_id = azurerm_cdn_frontdoor_profile.this.id

  security_policies {
    firewall {
      cdn_frontdoor_firewall_policy_id = azurerm_cdn_frontdoor_firewall_policy.this.id

      association {
        domain {
          cdn_frontdoor_domain_id = azurerm_cdn_frontdoor_endpoint.storefront.id
        }
        patterns_to_match = ["/*"]
      }
    }
  }
}
