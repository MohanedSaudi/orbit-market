variable "environment" {
  type = string
}

variable "location" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "vnet_cidr" {
  type    = string
  default = "10.20.0.0/16"
}

variable "subnet_cidrs" {
  type = object({
    aks               = string
    postgres          = string
    private_endpoints = string
    ingress           = string
  })
  default = {
    aks               = "10.20.0.0/20"
    postgres          = "10.20.16.0/24"
    private_endpoints = "10.20.17.0/24"
    ingress           = "10.20.18.0/24"
  }
}

variable "tags" {
  type    = map(string)
  default = {}
}
