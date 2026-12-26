// The choices of the viewer that a page keeps for the next visit. A value that is missing or not allowed (allowed has a
// list of values or a test by name) is the default; without storage the choices last for the visit.
export function createSettings(key, defaults, { allowed = {}, storageOf = () => localStorage } = {}) {
  let stored = null
  try {
    stored = JSON.parse(storageOf().getItem(key))
  } catch {
    // no storage, or a value of something else
  }

  const isValid = (name, value) => typeof value === typeof defaults[name] && (allowed[name]?.includes ? allowed[name].includes(value) : allowed[name]?.(value) ?? true)
  const values = Object.fromEntries(Object.entries(defaults).map(([name, value]) => [name, isValid(name, stored?.[name]) ? stored[name] : value]))
  return {
    ...values,
    set(name, value) {
      if (isValid(name, value)) {
        this[name] = value
        values[name] = value
        try {
          storageOf().setItem(key, JSON.stringify(values))
        } catch {
          // no storage: the choice lasts for the visit
        }
      }
    },
  }
}
