variable "environment" {
  type    = string
  default = "prod"
}

variable "location" {
  type    = string
  default = "uaenorth"
}

variable "dr_location" {
  type    = string
  default = "qatarcentral"
}

variable "postgres_version" {
  type    = string
  default = "18"
}

variable "postgres_backup_retention" {
  type    = number
  default = 35
}

variable "aks_kubernetes_version" {
  type    = string
  default = "1.31"
}

variable "container_registry_server" {
  type    = string
  default = "crorbitprodmena01.azurecr.io"
}

variable "api_image_tag" {
  type = string
}

variable "worker_image_tag" {
  type = string
}

variable "bff_image_tag" {
  type = string
}

variable "keycloak_image" {
  type    = string
  default = "quay.io/keycloak/keycloak:26.1.0"
}

variable "rabbitmq_image" {
  type    = string
  default = "rabbitmq:4.0-management-alpine"
}

variable "custom_domain_name" {
  type = string
}

variable "bff_origin_host_name" {
  type    = string
  default = "origin.orbitmarket.example"
}

variable "bff_private_link_service_id" {
  type    = string
  default = null
}

variable "log_analytics_workspace_sku" {
  type    = string
  default = "PerGB2018"
}

variable "alert_email_address" {
  type    = string
  default = "sre-oncall@orbitmarket.example"
}
