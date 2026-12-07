output "server" {
  value = azurerm_postgresql_flexible_server.this
}

output "fqdn" {
  value = azurerm_postgresql_flexible_server.this.fqdn
}

output "databases" {
  value = azurerm_postgresql_flexible_server_database.this
}
