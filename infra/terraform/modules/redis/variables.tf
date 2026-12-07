variable "environment" {
  type = string
}

variable "location" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "capacity" {
  type    = number
  default = 1
}

variable "private_endpoint_subnet_id" {
  type = string
}

variable "redis_private_dns_zone_id" {
  type = string
}

variable "tags" {
  type    = map(string)
  default = {}
}
