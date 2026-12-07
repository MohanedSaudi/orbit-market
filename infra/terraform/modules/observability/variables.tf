variable "environment" {
  type = string
}

variable "location" {
  type = string
}

variable "resource_group_name" {
  type = string
}

variable "aks_cluster_name" {
  type = string
}

variable "log_analytics_workspace_sku" {
  type    = string
  default = "PerGB2018"
}

variable "alert_email_address" {
  type    = string
  default = "sre-oncall@orbitmarket.example"
}

variable "tags" {
  type    = map(string)
  default = {}
}
