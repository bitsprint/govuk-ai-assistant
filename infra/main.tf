terraform {
  required_version = ">= 1.9, < 2.0"
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
  }
}

provider "azurerm" {
  features {}
  subscription_id = var.subscription_id
}

variable "subscription_id" {
  type = string
}

variable "search_name" {
  type        = string
  description = "Globally unique name for a NEW optional Search service."
}

variable "principal_object_id" {
  type        = string
  description = "Entra object ID of the developer identity running ingestion and local queries."
}

variable "enable_search" {
  type        = bool
  default     = false
  description = "Explicit opt-in. Free tier availability is not guaranteed. Review plan before apply."
}

data "azurerm_resource_group" "existing" {
  name = "rg-govuk-ai-dev"
}

resource "azurerm_search_service" "guidance" {
  count                         = var.enable_search ? 1 : 0
  name                          = var.search_name
  resource_group_name           = data.azurerm_resource_group.existing.name
  location                      = data.azurerm_resource_group.existing.location
  sku                           = "free"
  replica_count                 = 1
  partition_count               = 1
  local_authentication_enabled  = false
  authentication_failure_mode   = "http403"
  public_network_access_enabled = true
  tags                          = { project = "govuk-ai-assistant", environment = "dev" }
}

resource "azurerm_role_assignment" "search" {
  for_each             = var.enable_search ? toset(["Search Service Contributor", "Search Index Data Contributor"]) : toset([])
  scope                = azurerm_search_service.guidance[0].id
  role_definition_name = each.value
  principal_id         = var.principal_object_id
}

output "search_endpoint" {
  value = var.enable_search ? "https://${azurerm_search_service.guidance[0].name}.search.windows.net" : null
}
