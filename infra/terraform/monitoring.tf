resource "azurerm_monitor_scheduled_query_rules_alert_v2" "security_failures" {
  count                   = local.deploy_apps && var.security_alert != null ? 1 : 0
  name                    = "${local.resource_prefix}-security-failures"
  resource_group_name     = var.resource_group_name
  location                = var.location
  evaluation_frequency    = "PT1M"
  window_duration         = "PT5M"
  scopes                  = [azurerm_log_analytics_workspace.main.id]
  severity                = 2
  enabled                 = true
  auto_mitigation_enabled = true
  skip_query_validation   = false
  display_name            = "Identity API security failures"
  description             = "Authentication, forbidden response, or inaccessible tenant failure threshold reached."

  criteria {
    query                   = <<-KQL
      ContainerAppConsoleLogs
      | where _ResourceId =~ base64_decode_tostring('${base64encode(azurerm_container_app_environment.main.id)}')
      | where ContainerAppName == base64_decode_tostring('${base64encode(local.names.api_app)}')
      | extend Lines = split(Log, '\n')
      | mv-expand Line = Lines to typeof(string)
      | where trim(' +', trim_end('\r', Line)) in ('IDENTITY_SECURITY_FAILURE authentication', 'IDENTITY_SECURITY_FAILURE forbidden', 'IDENTITY_SECURITY_FAILURE tenant_inaccessible')
    KQL
    time_aggregation_method = "Count"
    operator                = "GreaterThanOrEqual"
    threshold               = var.security_alert.threshold

    failing_periods {
      minimum_failing_periods_to_trigger_alert = 1
      number_of_evaluation_periods             = 1
    }
  }
  action {
    action_groups = [var.security_alert.action_group_id]
  }
}
