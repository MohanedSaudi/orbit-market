variable "container_registry_server" {
  type = string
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
  type = string
}

variable "rabbitmq_image" {
  type = string
}

variable "workload_identity_client_id" {
  type = string
}

variable "key_vault_name" {
  type = string
}

variable "postgres_fqdn" {
  type = string
}

variable "redis_hostname" {
  type = string
}

variable "redis_ssl_port" {
  type = number
}

variable "environment" { type = string }
variable "tenant_id" { type = string }
variable "ingress_subnet_name" { type = string }
variable "custom_domain_name" { type = string }
