import { formatTicketNumber, keptTickets, ticketsFiled } from '@/components/apps/crm/crm-desk'
import {
  crmActions,
  type CrmSettings,
  type CrmState,
  type CrmTicket,
  type TectonicResult,
  type TicketResult,
} from '@/components/apps/crm/crm-schemas'
import { defineMockActions, type MockAction } from '../apps'

/**
 * The two actions of the CRM application in the mock, by the rules of the real one (Apps.Crm/src/CrmApp.cs), so a
 * visitor of the mock and the e2e tests see the same kinds of outcomes: Done, Refused with the application's
 * reason, and InvalidInput. The texts are the real application's.
 *
 * One thing is simpler. The real application counts the tickets of a session in a member that it does not answer;
 * the mock reads the count from the number of the newest ticket, which carries it.
 */
export const crmMockActions: Record<string, MockAction<CrmSettings, CrmState>> = {
  [crmActions.tickets]: ({ settings, state, body, now, done, invalid }) => {
    const { tickets, support } = settings
    // The category of the list, not the text that came.
    const category = tickets.categories.find((entry) => entry === body.category)
    if (category === undefined) {
      return invalid("A ticket takes a category: one of tickets.categories of this tenant's settings.")
    }

    const number = formatTicketNumber(
      tickets.numberFormat,
      tickets.prefix,
      ticketsFiled(state.tickets, tickets.numberFormat) + 1,
    )
    const ticket: CrmTicket = { number, category, priority: tickets.priority, createdAt: now }
    // A member that the tenant does not have is absent in the answer, as in the real one.
    const result: TicketResult = {
      number,
      category,
      priority: tickets.priority,
      queue: tickets.queue,
      escalateTo: tickets.escalateTo,
      respondWithinMinutes: support.responseMinutes,
      autoReply: tickets.autoReply,
    }

    return done(result, { ...state, tickets: [...state.tickets.slice(1 - keptTickets), ticket] })
  },

  [crmActions.tectonics]: ({ settings, done, refused }) => {
    if (!settings.threats) {
      return refused('This desk files tickets about things that fall. It does not move tectonic plates.')
    }
    if (!settings.threats.tectonicDisruption) {
      return refused('Tectonic disruption is switched off for this team. Try a friendly letter first.')
    }

    const result: TectonicResult = {
      magnitude: 4.2,
      platesMovedCentimeters: 4,
      message: 'The plates moved four centimeters. Nobody was hurt, and everybody got the message.',
    }
    return done(result)
  },
}

export default defineMockActions<CrmSettings, CrmState>('crm', crmMockActions)
