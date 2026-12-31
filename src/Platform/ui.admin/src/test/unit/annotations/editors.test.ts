import { describe, expect, it } from 'vitest'
import { defineComponent, h, ref } from 'vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import DocumentEditor from '@/components/editor/DocumentEditor.vue'
import ValuesEditor from '@/components/annotations/ValuesEditor.vue'
import { mountInApp, settle } from '../../helpers'

describe('DocumentEditor', () => {
  it('serializes the value in the chosen format and emits parsed values', async () => {
    const view = mountInApp(DocumentEditor, { modelValue: { b: 1, a: [true] }, format: 'yaml' })
    await settle()
    const textarea = view.host.find('textarea')

    expect(textarea.element.value).toBe('b: 1\na:\n  - true\n')

    await textarea.setValue('b: 2\na: []\n')
    expect(view.inner().emitted('update:modelValue')?.at(-1)).toEqual([{ b: 2, a: [] }])
    view.host.unmount()
  })

  it('keeps the last valid value and blocks the format switch on a syntax error', async () => {
    const view = mountInApp(DocumentEditor, { modelValue: { a: 1 }, format: 'json' })
    await settle()

    await view.host.find('textarea').setValue('{ "a": ')
    await settle()

    expect(view.inner().emitted('update:valid')?.at(-1)).toEqual([false])
    expect(view.host.text()).toContain('Line 1: Value expected')

    await view.setProps({ format: 'yaml' })

    expect(view.inner().emitted('update:format')?.at(-1)).toEqual(['json'])
    expect(view.host.text()).toContain('Fix the syntax error at line 1 first.')
    view.host.unmount()
  })

  it('switches the format from the last valid value', async () => {
    const view = mountInApp(DocumentEditor, { modelValue: { a: 1 }, format: 'json' })
    await settle()

    await view.setProps({ format: 'yaml' })

    expect(view.host.find('textarea').element.value).toBe('a: 1\n')
    view.host.unmount()
  })

  it('shows semantic issues from validate', async () => {
    const view = mountInApp(DocumentEditor, {
      modelValue: { Name: 'x' },
      format: 'json',
      validate: () => [{ path: 'Name', message: 'cannot change.' }],
    })
    await settle()

    expect(view.host.text()).toContain('Name cannot change.')
    expect(view.inner().emitted('update:valid')?.at(-1)).toEqual([false])
    view.host.unmount()
  })
})

describe('ValuesEditor', () => {
  function mountValues(initial: Record<string, unknown>) {
    const model = ref(initial)
    const view = mountInApp(ValuesEditor, {
      modelValue: model.value,
      'onUpdate:modelValue': (value: Record<string, unknown>) => {
        model.value = value
        void view.setProps({ modelValue: value })
      },
    })
    return { view, model }
  }

  it('edits primitive values and keeps the key order', async () => {
    const { view, model } = mountValues({ tier: 'gold', retries: 3 })
    await settle()

    await view.host.findAll('input[aria-label="Value"]')[0]!.setValue('silver')
    await settle()

    expect(model.value).toEqual({ tier: 'silver', retries: 3 })
    view.host.unmount()
  })

  it('shows numbers with all their fraction digits', async () => {
    const { view } = mountValues({ threshold: 0.12345, big: 1234567 })
    await settle()

    const values = view.host.findAll('input[aria-label="Value"]').map((input) => (input.element as HTMLInputElement).value)
    expect(values).toEqual(['0.12345', '1234567'])
    view.host.unmount()
  })

  it('adds rows with unique keys and reports duplicates', async () => {
    const { view, model } = mountValues({ key1: 'a' })
    await settle()

    await view.host
      .findAll('button')
      .find((button) => button.text().includes('Add value'))!
      .trigger('click')
    await settle()

    expect(Object.keys(model.value)).toEqual(['key1', 'key2'])

    await view.host.findAll('input[aria-label="Value key"]')[1]!.setValue('key1')
    await settle()

    expect(view.host.text()).toContain('Duplicate keys: key1')
    view.host.unmount()
  })
})

// The annotation form shows the editor inside <UFormField label="Values">, whose label and id must not reach a single
// control of it (424-596).
describe('ValuesEditor in its form field', () => {
  async function mountField(initial: Record<string, unknown>, error?: string) {
    const model = ref(initial)
    const Field = defineComponent({
      setup: () => () =>
        h(
          UFormField,
          { label: 'Values', name: 'Values', error },
          {
            default: () =>
              h(ValuesEditor, {
                modelValue: model.value,
                'onUpdate:modelValue': (value: Record<string, unknown>) => (model.value = value),
              }),
          },
        ),
    })
    const { host } = mountInApp(Field)
    await settle()
    const label = (text: string) => host.findAll('label').find((candidate) => candidate.text() === text)!
    return {
      host,
      label,
      editAll: () => host.findAll('[role="switch"]')[0]!,
      keys: () => host.findAll('input[aria-label="Value key"]'),
      /** The text that aria-describedby of the element points to. */
      reasonOf: (element: { attributes: (name: string) => string | undefined }) => {
        const id = element.attributes('aria-describedby')
        return id ? host.find(`[id="${id}"]`).text() : undefined
      },
      // the element's own click, which activates the control of the label as a browser does
      clickLabel: async (text: string) => {
        ;(label(text).element as HTMLLabelElement).click()
        await settle()
      },
    }
  }

  it('names the switch by its own label, not by the label of the field', async () => {
    const { host, label, editAll } = await mountField({ region: 'eu' })

    expect(editAll().attributes('aria-label')).toBe('Edit all as JSON/YAML')
    expect(label('Edit all as JSON/YAML').attributes('for')).toBe(editAll().attributes('id'))
    expect(label('Values').attributes('for')).toBeUndefined()
    host.unmount()
  })

  it('turns the switch on by its own label only', async () => {
    const { host, editAll, clickLabel } = await mountField({ region: 'eu' })

    await clickLabel('Values')

    expect(editAll().attributes('aria-checked')).toBe('false')
    expect(host.findAll('input[aria-label="Value key"]')).toHaveLength(1)

    await clickLabel('Edit all as JSON/YAML')

    expect(editAll().attributes('aria-checked')).toBe('true')
    expect(host.find('textarea').exists()).toBe(true)
    host.unmount()
  })

  it('gives no two controls the same id and keeps the names of the row controls', async () => {
    const { host } = await mountField({ region: 'eu', retries: 3, enabled: true, tags: ['a'] })

    const ids = host.findAll('[id]').map((element) => element.attributes('id'))
    expect(ids).toEqual([...new Set(ids)])
    expect(host.findAll('[aria-label="Value key"]')).toHaveLength(4)
    expect(host.findAll('[aria-label="Value type"]')).toHaveLength(4)
    expect(host.findAll('[role="switch"]').map((element) => element.attributes('aria-label'))).toEqual([
      'Edit all as JSON/YAML',
      'Value',
    ])
    host.unmount()
  })

  it('names the group of values and describes it by the error of the field', async () => {
    const { host, reasonOf } = await mountField({ region: 'eu' }, 'Values must have at most 100 keys.')

    expect(reasonOf(host.get('[role="group"][aria-label="Values"]'))).toBe('Values must have at most 100 keys.')
    expect(host.findAll('[aria-invalid="true"]')).toHaveLength(0)
    host.unmount()
  })

  it('has no description without an error', async () => {
    const { host, reasonOf } = await mountField({ region: 'eu' })

    expect(reasonOf(host.get('[role="group"][aria-label="Values"]'))).toBeUndefined()
    host.unmount()
  })

  it('marks only the empty key as invalid, with the error of the field as its reason', async () => {
    const { host, keys, reasonOf } = await mountField({ region: 'eu', '': 'x' }, 'Value keys cannot be empty.')

    const invalid = host.findAll('[aria-invalid="true"]').map((element) => element.element)
    expect(invalid).toEqual([keys()[1]!.element])
    expect(keys().map(reasonOf)).toEqual([undefined, 'Value keys cannot be empty.'])
    host.unmount()
  })

  it('marks both keys of a duplicate as invalid, with the duplicate as their reason', async () => {
    const { host, keys, reasonOf } = await mountField({ region: 'eu', tier: 'gold', plan: 'pro' })

    await keys()[1]!.setValue('region')
    await settle()

    expect(keys().map((key) => key.attributes('aria-invalid'))).toEqual(['true', 'true', 'false'])
    expect(keys().map(reasonOf)).toEqual(['Duplicate keys: region', 'Duplicate keys: region', undefined])
    host.unmount()
  })

  it('does not call two empty keys a duplicate', async () => {
    const { host, keys, reasonOf } = await mountField(
      { region: 'eu', tier: 'gold', plan: 'pro' },
      'Value keys cannot be empty.',
    )

    await keys()[0]!.setValue('')
    await keys()[1]!.setValue(' ')
    await settle()

    expect(host.text()).not.toContain('Duplicate keys')
    expect(keys().map((key) => key.attributes('aria-invalid'))).toEqual(['true', 'true', 'false'])
    expect(keys().map(reasonOf)).toEqual(['Value keys cannot be empty.', 'Value keys cannot be empty.', undefined])
    host.unmount()
  })
})
