output "key_vault" {
  value = azurerm_key_vault.this
}

output "key_vault_id" {
  value = azurerm_key_vault.this.id
}

output "key_vault_name" {
  value = azurerm_key_vault.this.name
}

output "workload_identity_id" {
  value = azurerm_user_assigned_identity.workloads.id
}

output "workload_identity_client_id" {
  value = azurerm_user_assigned_identity.workloads.client_id
}

output "workload_identity_principal_id" {
  value = azurerm_user_assigned_identity.workloads.principal_id
}
