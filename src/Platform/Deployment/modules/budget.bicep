// A monthly budget of one resource group: every cost of the group, with emails at 50 % and 100 % of the actual cost and
// at 100 % of the forecast. A budget of a group lives in the group, so it goes when the group is deleted; the platform's
// two budgets (main.bicep) are the subscription's and stay. Free, like every budget; its warning comes a day or a few
// after the cost.

param name string

@description('The monthly amount in the billing currency.')
@minValue(1)
param amount int

@description('The first day of the budget\'s first month (yyyy-MM-01): the month of the run that creates it, or a later one. Never moved while the budget exists.')
param startDate string

@description('The email address of the alerts.')
@minLength(3)
param contactEmail string

resource budget 'Microsoft.Consumption/budgets@2026-06-01' = {
  name: name
  properties: {
    category: 'Cost'
    amount: amount
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: startDate
    }
    notifications: {
      actual50: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 50
        thresholdType: 'Actual'
        contactEmails: [contactEmail]
      }
      actual100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Actual'
        contactEmails: [contactEmail]
      }
      forecasted100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: [contactEmail]
      }
    }
  }
}

output name string = budget.name
