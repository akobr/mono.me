import { describe, expect, it } from 'vitest'
import { adminLink, defaultStageView, exhibitionView } from '@/utils/admin-links'

const stage = { organization: 'fourth-wall', project: 'toons-and-tyrants', view: 'stage' }

describe('links into the admin UI', () => {
  it('open the annotations of a view by default', () => {
    expect(adminLink('https://app.2s.42for.net', stage)).toBe(
      'https://app.2s.42for.net/fourth-wall/toons-and-tyrants/stage/annotations',
    )
  })

  it('open a path below the view, with its query', () => {
    expect(adminLink('https://app.2s.42for.net', stage, 'modeling/compare?key=usg.acme.crm&to=default')).toBe(
      'https://app.2s.42for.net/fourth-wall/toons-and-tyrants/stage/modeling/compare?key=usg.acme.crm&to=default',
    )
    expect(adminLink('https://app.2s.42for.net', stage, '/configurations/exe.acme.crm.rocket-skates')).toBe(
      'https://app.2s.42for.net/fourth-wall/toons-and-tyrants/stage/configurations/exe.acme.crm.rocket-skates',
    )
  })

  it('take an admin address with or without a trailing slash', () => {
    expect(adminLink('http://localhost:5173/', { ...stage, view: exhibitionView }, 'graph')).toBe(
      'http://localhost:5173/fourth-wall/toons-and-tyrants/default/graph',
    )
  })

  it('encode the names, which come from a backend', () => {
    expect(adminLink('https://app.2s.42for.net', { organization: 'a/b', project: 'c d', view: '?x' }, 'graph')).toBe(
      'https://app.2s.42for.net/a%2Fb/c%20d/%3Fx/graph',
    )
  })

  it('name the two views of the exhibition', () => {
    expect(exhibitionView).toBe('default')
    expect(defaultStageView).toBe('stage')
  })
})
