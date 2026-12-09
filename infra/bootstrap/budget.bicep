targetScope = 'resourceGroup'

@description('Monthly budget amount in the billing currency.')
@minValue(1)
param amount int = 5

@description('Email address that receives the budget alerts.')
param contactEmail string

@description('Budget start date: the first day of a month, formatted yyyy-MM-dd.')
param startDate string

@description('Budget end date, formatted yyyy-MM-dd.')
param endDate string = '2035-12-31'

resource budget 'Microsoft.Consumption/budgets@2026-06-01' = {
  name: 'budget-${resourceGroup().name}'
  properties: {
    category: 'Cost'
    amount: amount
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: startDate
      endDate: endDate
    }
    notifications: {
      actual80: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 80
        thresholdType: 'Actual'
        contactEmails: [
          contactEmail
        ]
      }
      forecasted100: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: [
          contactEmail
        ]
      }
    }
  }
}
