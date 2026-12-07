variable "environment" {
  type = string
}

variable "location" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "name_suffix" {
  type    = string
  default = "mena01"
}

variable "private_endpoint_subnet_id" {
  type = string
}

variable "vault_private_dns_zone_id" {
  type = string
}

variable "tags" {
  type    = map(string)
  default = {}
}
