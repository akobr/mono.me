// The shared rules of comparing two recordings, a copy of src/Libraries/Testing/conformance/rules.json, because the page's
// Content Security Policy allows no request for a file. Written by tools/comparison-rules.mjs; do not edit it.
export const Rules = {
  steps: {
    weights: { title: 0.35, expected: 0.25, events: 0.4 },
    threshold: 0.3,
    sameNumberBonus: 0.05,
    movedThreshold: 0.6,
  },
  events: {
    weights: { name: 0.2, target: 0.4, text: 0.4 },
    threshold: 0.65,
    data: ['fill', 'type', 'selectOption'],
  },
  blocks: { threshold: 0.8, changeThreshold: 0.5, context: 3 },
  toastRegions: ['Notifications'],
  names: [
    { about: 'at-<date>-<time>-<4>-<kind>-<4 hex>-<words>, a generated name that says its kind, in lower case whatever the text; cli- in the tests of a command-line tool', pattern: '(ui-tests\\+)?(?<![0-9A-Za-z_])(?:at|cli)-[0-9]{8}-[0-9]{6}-[0-9a-z]{4}-([a-z]+)(?=-[0-9a-f]{4}(?![0-9a-z]))(?:-(?:[0-9a-f]{1,4}(?![0-9a-z])|[a-z]+(?![0-9a-z])))*', replacement: '$1<$2>' },
    { about: 'The same without a kind; without the 4 hex the words after it are the test\'s own', pattern: '(ui-tests\\+)?(?<![0-9A-Za-z_])(?:at|cli)-[0-9]{8}-[0-9]{6}-[0-9a-z]{4}(?:-[0-9a-f]{4}(?![0-9a-z])(?:-(?:[0-9a-f]{1,4}(?![0-9a-z])|[a-z]+(?![0-9a-z])))*)?', replacement: '$1<name>' },
    { about: 'at_<date>_<time>_<4>.<word>_<4 hex>, a generated key, also as a regular expression', pattern: '(?<![0-9A-Za-z_])(?:at|cli)_[0-9]{8}_[0-9]{6}_[0-9a-z]{4}\\\\?\\.[a-z]+_[0-9a-f]{1,4}', replacement: '<kv>' },
    { about: 'The first part of such a key', pattern: '(?<![0-9A-Za-z_])(?:at|cli)_[0-9]{8}_[0-9]{6}_[0-9a-z]{4}', replacement: '<kv-root>' },
  ],
  patterns: [
    { pattern: '[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\\.[0-9]+)?)?(?:Z|[+-][0-9]{2}:?[0-9]{2})?', replacement: '<time>' },
    { pattern: '(?<![0-9A-Za-z])[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}(?![0-9A-Za-z])', replacement: '<guid>' },
    { pattern: '(?<![0-9-])[0-9]{4}-[0-9]{2}-[0-9]{2}(?![0-9-])', replacement: '<date>' },
    { pattern: '(?<![0-9]\\.?)[0-9]{2}\\.[0-9]{2}\\.[0-9]{4}(?!\\.?[0-9])', replacement: '<date dd.mm.yyyy>' },
    { pattern: '(?<![0-9]/?)[0-9]{2}/[0-9]{2}/[0-9]{4}(?!/?[0-9])', replacement: '<date nn/nn/yyyy>' },
    { pattern: '(?<![0-9])[0-9]{1,2} (?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) [0-9]{4}(?![0-9])', replacement: '<date d mmm yyyy>' },
    { pattern: '(?<=<date[^<>]*>) [0-9]{2}:[0-9]{2}(?![0-9:])', replacement: ' <time>' },
    { pattern: '(?<=<date[^<>]*> <time>) GMT\\+[12](?![0-9:])', replacement: ' <zone>' },
    { pattern: '(?<=-)[0-9]{8}-[0-9]{6}Z(?=\\.zip)', replacement: '<time>' },
    { pattern: '(?<![0-9A-Za-z_-])mach-[0-9a-f]{5,6}(?![0-9A-Za-z_-])', replacement: '<machine-id>' },
    { pattern: '(?<![0-9A-Za-z_])obj_[0-9A-F]{8}(?![0-9A-Za-z_])', replacement: '<object-id>' },
    { pattern: '(?<![0-9A-Za-z_])del_[0-9a-z]{9,12}(?![0-9A-Za-z_])', replacement: '<deletion-id>' },
    { pattern: '(?<![0-9A-Za-z])[0-9A-F]{40}(?![0-9A-Za-z])', replacement: '<thumbprint>' },
    { pattern: '(?<![0-9A-Za-z])[0-9A-F]{8,16}(?=…)', replacement: '<thumbprint>' },
    { pattern: '[A-Za-z0-9_-]{300,}', replacement: '<key>' },
    { pattern: '(?<![0-9A-Za-z_])[1-9] minutes? ago(?![0-9A-Za-z_])', replacement: 'just now' },
    { pattern: '(?<![0-9A-Za-z_])23 hours ago(?![0-9A-Za-z_])', replacement: 'yesterday' },
  ],
  soft: [
    { about: 'A key that a test generates', pattern: '-----BEGIN PUBLIC KEY-----[\\s\\S]+?-----END PUBLIC KEY-----', replacement: '<public-key>' },
    { about: 'Generated words before a generated name, which a test types', only: 'action', pattern: '"[^"]*? \\(<name>\\)', replacement: '"<text> (<name>)' },
    { about: 'The time of an archive in a pattern', pattern: '(?<![0-9A-Za-z_])[0-9]{8}-[0-9]{6}Z(?=\\\\?\\.zip)', replacement: '<time>' },
    { about: 'A secret, shown or hidden', pattern: '(?<![0-9A-Za-z_])st_[0-9a-f]{40}(?![0-9A-Za-z_])|\\*\\*\\*', replacement: '<secret>' },
    { about: 'A short random id: digits and letters, or 8 digits, because a shorter number says something', pattern: '(?<![0-9A-Za-z])(?=[0-9]{8}(?![0-9A-Za-z])|[0-9]*[a-f][0-9a-f]*[0-9]|[0-9]+[a-f])[0-9a-f]{4,8}(?![0-9A-Za-z])', replacement: '<hex>' },
  ],
}
