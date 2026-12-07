variable "environment" {
  type = string
}

variable "location" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "kubernetes_version" {
  type    = string
  default = "1.31"
}

variable "aks_subnet_id" {
  type = string
}

variable "workload_identity_id" {
  type = string
}

variable "workload_vm_size" {
  type    = string
  default = "Standard_D4ds_v5"
}

variable "messaging_vm_size" {
  type    = string
  default = "Standard_D4ds_v5"
}

variable "tags" {
  type    = map(string)
  default = {}
}
