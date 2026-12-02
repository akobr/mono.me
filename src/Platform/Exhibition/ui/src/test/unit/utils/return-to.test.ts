import { describe, expect, it } from 'vitest'
import { safeReturnTo } from '@/utils/return-to'

// AuthKit round-trips the state of a sign-in through the address without integrity protection, and `?then=` of the
// wizard is typed by anyone: both are untrusted, and only a path of this origin may be followed.
const origin = 'https://exhibition.2s.42for.net'

describe('safeReturnTo', () => {
  it.each([
    ['/', '/'],
    ['/apps', '/apps'],
    ['/?step=account&then=/scenarios/kaboom', '/?step=account&then=/scenarios/kaboom'],
    ['/apps/crm?tenant=exe.acme.crm.rocket-skates#settings', '/apps/crm?tenant=exe.acme.crm.rocket-skates#settings'],
    ['/scenarios/../apps', '/apps'],
    ['/scenarios/kaboom', '/scenarios/kaboom'],
    // Two slashes inside a path lead nowhere else.
    ['/a//b', '/a//b'],
  ])('keeps the same-origin path %s', (value, expected) => {
    expect(safeReturnTo(value, origin)).toBe(expected)
  })

  // The URL parser drops a dot segment, so each of these is a path of this origin that starts with two slashes: a
  // link would read it as another host.
  it.each([
    '/.//evil.example',
    '/%2e//evil.example',
    '/.\\/evil.example',
    '/..//evil.example',
    '/a/..//evil.example',
    '/.//evil.example/apps?x=1#y',
  ])('refuses %s, which normalizes to a protocol-relative address', (value) => {
    expect(safeReturnTo(value, origin)).toBeUndefined()
  })

  it.each([
    'https://evil.example/',
    'http://exhibition.2s.42for.net/apps',
    '//evil.example/apps',
    '/\\evil.example/apps',
    'javascript:alert(1)',
    'apps',
    '',
  ])('refuses %s', (value) => {
    expect(safeReturnTo(value, origin)).toBeUndefined()
  })

  it.each([undefined, null, 42, ['/apps'], { returnTo: '/apps' }])('refuses %s, which is not a string', (value) => {
    expect(safeReturnTo(value, origin)).toBeUndefined()
  })
})
