output "frontdoor_profile" {
  value = azurerm_cdn_frontdoor_profile.this
}

output "endpoint_hostname" {
  value = azurerm_cdn_frontdoor_endpoint.storefront.host_name
}
