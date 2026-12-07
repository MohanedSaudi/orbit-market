locals {
  subnets = {
    aks = {
      address_prefixes                              = [var.subnet_cidrs.aks]
      private_endpoint_network_policies             = "Disabled"
      private_link_service_network_policies_enabled = true
      delegation                                    = null
    }
    postgres = {
      address_prefixes                              = [var.subnet_cidrs.postgres]
      private_endpoint_network_policies             = "Disabled"
      private_link_service_network_policies_enabled = true
      delegation = {
        name    = "postgres-flexible"
        service = "Microsoft.DBforPostgreSQL/flexibleServers"
        actions = ["Microsoft.Network/virtualNetworks/subnets/join/action"]
      }
    }
    private_endpoints = {
      address_prefixes                              = [var.subnet_cidrs.private_endpoints]
      private_endpoint_network_policies             = "Disabled"
      private_link_service_network_policies_enabled = true
      delegation                                    = null
    }
    ingress = {
      address_prefixes                              = [var.subnet_cidrs.ingress]
      private_endpoint_network_policies             = "Disabled"
      private_link_service_network_policies_enabled = false
      delegation                                    = null
    }
  }

  private_dns_zones = toset([
    "privatelink.postgres.database.azure.com",
    "privatelink.redis.cache.windows.net",
    "privatelink.vaultcore.azure.net",
  ])
}

resource "azurerm_virtual_network" "this" {
  name                = "vnet-orbit-${var.environment}"
  location            = var.location
  resource_group_name = var.resource_group_name
  address_space       = [var.vnet_cidr]
  tags                = var.tags
}

resource "azurerm_subnet" "this" {
  for_each = local.subnets

  name                                          = "snet-${each.key}-${var.environment}"
  resource_group_name                           = var.resource_group_name
  virtual_network_name                          = azurerm_virtual_network.this.name
  address_prefixes                              = each.value.address_prefixes
  private_endpoint_network_policies             = each.value.private_endpoint_network_policies
  private_link_service_network_policies_enabled = each.value.private_link_service_network_policies_enabled

  dynamic "delegation" {
    for_each = each.value.delegation == null ? [] : [each.value.delegation]
    content {
      name = delegation.value.name
      service_delegation {
        name    = delegation.value.service
        actions = delegation.value.actions
      }
    }
  }
}

resource "azurerm_network_security_group" "data" {
  name                = "nsg-orbit-data-${var.environment}"
  location            = var.location
  resource_group_name = var.resource_group_name
  tags                = var.tags

  security_rule {
    name                       = "AllowAksToData"
    priority                   = 100
    direction                  = "Inbound"
    access                     = "Allow"
    protocol                   = "Tcp"
    source_port_range          = "*"
    destination_port_ranges    = ["5432", "6380", "443"]
    source_address_prefix      = var.subnet_cidrs.aks
    destination_address_prefix = "*"
  }

  security_rule {
    name                       = "DenyAllInbound"
    priority                   = 4096
    direction                  = "Inbound"
    access                     = "Deny"
    protocol                   = "*"
    source_port_range          = "*"
    destination_port_range     = "*"
    source_address_prefix      = "*"
    destination_address_prefix = "*"
  }
}

resource "azurerm_subnet_network_security_group_association" "private_endpoints" {
  subnet_id                 = azurerm_subnet.this["private_endpoints"].id
  network_security_group_id = azurerm_network_security_group.data.id
}

resource "azurerm_private_dns_zone" "this" {
  for_each = local.private_dns_zones

  name                = each.value
  resource_group_name = var.resource_group_name
  tags                = var.tags
}

resource "azurerm_private_dns_zone_virtual_network_link" "this" {
  for_each = azurerm_private_dns_zone.this

  name                  = "link-${replace(each.key, ".", "-")}"
  resource_group_name   = var.resource_group_name
  private_dns_zone_name = each.value.name
  virtual_network_id    = azurerm_virtual_network.this.id
  registration_enabled  = false
  tags                  = var.tags
}
