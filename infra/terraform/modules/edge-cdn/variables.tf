variable "environment" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "bff_origin_host_name" {
  type = string
}

variable "custom_domain_name" {
  type = string
}

variable "tags" {
  type    = map(string)
  default = {}
}
