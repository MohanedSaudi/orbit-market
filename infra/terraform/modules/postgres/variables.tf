variable "environment" {
  type = string
}

variable "location" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "postgres_version" {
  type    = string
  default = "18"
}

variable "sku_name" {
  type    = string
  default = "GP_Standard_D4ds_v5"
}

variable "storage_mb" {
  type    = number
  default = 131072
}

variable "backup_retention_days" {
  type    = number
  default = 35
  validation {
    condition     = var.backup_retention_days >= 7 && var.backup_retention_days <= 35
    error_message = "PITR backup retention must be between 7 and 35 days."
  }
}

variable "delegated_subnet_id" {
  type = string
}

variable "private_dns_zone_id" {
  type = string
}

variable "workload_identity_principal_id" {
  type = string
}

variable "workload_identity_name" {
  type    = string
  default = "id-orbit-workloads-prod"
}

variable "tags" {
  type    = map(string)
  default = {}
}
