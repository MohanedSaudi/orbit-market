output "frontdoor_profile" {
  value = azurerm_cdn_frontdoor_profile.this
}

output "endpoint_hostname" {
  value = azurerm_cdn_frontdoor_endpoint.storefront.host_name
}

output "waf_policy" { value = azurerm_cdn_frontdoor_firewall_policy.this }
output "bff_origin" { value = azurerm_cdn_frontdoor_origin.bff }
