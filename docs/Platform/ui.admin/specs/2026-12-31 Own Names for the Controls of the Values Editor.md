# Own Names for the Controls of the Values Editor

Linear: [424-596](https://linear.app/424fun/issue/424-596/admin-ui-a-screen-reader-reads-the-switch-edit-all-as-jsonyaml-as) — Admin UI: a screen reader reads the switch "Edit all as JSON/YAML" as "Values".

## Problem

In the annotation form, the switch with the visible label "Edit all as JSON/YAML" has the accessible name "Values". A screen reader user cannot tell what it does, and voice control by the visible label fails (WCAG 2.5.3, Label in Name).

The same cause has two more effects:

- A click on the field's label "Values" toggles the switch. The issue expected this from the code; it is now confirmed.
- Every control of every row has the same `id` as the switch, so the page has duplicate ids.

## Current State

**The markup.** `AnnotationForm.vue:400` wraps the whole editor in one form field:

```vue
<UFormField label="Values" name="Values" :error="errors.Values">
  <ValuesEditor v-model="valuesField" :disabled="readonly" />
</UFormField>
```

`ValuesEditor.vue:109` has the switch with its own label, and lines 142–186 have the controls of a row: `UInput` (key), `USelect` (type) and `UInput`, `UInputNumber` or `USwitch` (value). The row controls have an `aria-label`.

**How Nuxt UI 4.11.3 wires a field** (`composables/useFormField.js`, `components/FormField.vue`):

- `UFormField` provides an id. Its label is `<label for="<id>">`.
- A control inside it takes this id when it has none: `id: props?.id ?? inputId?.value`.
- A control that has an `id` of its own hands it back to the field: `inputId.value = props.id`. The label's `for` then follows the control.
- With an error on the field, every control gets the error color, `aria-invalid="true"` and an `aria-describedby` to the message.

**How the switch gets its name.** `SwitchRoot` of Reka UI sets `aria-label` to the text of the first `[for="<id>"]` in the document. That is the field's label, which stands before the switch's own label.

**Measured** with a throwaway unit test (`UFormField` around the editor, Vitest with happy-dom, 2026-12-31):

| Variant | Label "Values" | `aria-label` of the switch | A click on "Values" | Ids |
| --- | --- | --- | --- | --- |
| Today | `for="v-0"` | `Values` | turns the switch on | ten elements with `v-0` |
| The switch has its own `id` (`useId()`), the issue's idea | `for="v-1"`, the switch's id | `Values` | turns the switch on | still shared with the rows |
| `useFormField(undefined, { bind: false })` in the component around the controls | no `for` | the switch's own label | does nothing | unique |

So an own `id` on the switch does not fix it.

**Other form fields.** A scan of every `<UFormField>` in `app/` for more than one control, or a control with a visible label of its own, found no other field with this problem. `ZonedDateTimeInput` (Valid from, Expires) also gives one id to its date and its time. Both have an `aria-label`, so their names are right, and a click on the label moves the focus to the date, as it should. Only the duplicate id is wrong there. It is not part of this change.

**The tests.**

- `test/unit/annotations/editors.test.ts` mounts `ValuesEditor` without a form field, so it cannot see the problem.
- `ValuesEditAllSwitch` in `src/Platform/UI.Admin.Automation/src/Pages/AnnotationForm.cs:86-90` accepts both names and says why. Only `AnnotationForm_Values_TypedRowsAndDuplicates` (Testiny case 207) uses it. The case's text already has the right name.

## Proposed Changes

### 1. `ValuesEditor.vue` is one field made of many controls

The component calls Nuxt UI's `useFormField(undefined, { bind: false })`, as `URadioGroup` and `UCheckboxGroup` do. This does three things:

- the field's label gets no `for`, so it points to no single control;
- the controls inside no longer see the field, so each has its own id or none;
- the component gets the field's `ariaAttrs`.

Its root element becomes the thing that the field names and describes:

- `role="group"` and `aria-label="Values"`, so the group still has a name. The name is fixed in the component, as in `LabelsInput` and `TimeZoneSelect`, and as the text editor in this component already does;
- `aria-describedby` from `ariaAttrs`, so the group is described by the field's error message.

`aria-invalid` of `ariaAttrs` is left out, because the role `group` does not support it.

### 2. Only the wrong key is marked as invalid

Without the field, an error on "Values" no longer colors all controls and marks them as invalid. This is better: today one empty key also turns the right rows red. The editor already knows which keys are wrong (empty or duplicate) and colors them. The same condition now also sets `aria-invalid` on that key's input. The condition moves from the template into one function, because three attributes use it.

An error that no single key causes, such as a limit that the API reports, is shown under the field as before, and it describes the group.

### 3. Unit tests (`test/unit/annotations/editors.test.ts`)

A new `describe` mounts `ValuesEditor` inside `<UFormField label="Values">`:

- the switch is named "Edit all as JSON/YAML", and its label is the only one that points to it;
- a click on the label "Values" leaves the switch off and the rows in place; a click on the switch's own label turns it on;
- no two elements share an id, and the row controls keep their names;
- the group is named "Values" and is described by the field's error;
- with an error on the field, only the wrong key is `aria-invalid`.

One test in `test/unit/annotations/annotation-form-save.test.ts` checks the name and the click in the real `AnnotationForm`, so a change of the form's markup is noticed too.

The tests are written first and must fail on today's code.

### 4. The page object

`ValuesEditAllSwitch` finds the switch by the name "Edit all as JSON/YAML" only, and the comment about the bug goes. No test, case text or snapshot of the cases changes.

### 5. Checks

- Admin UI: lint, type check and build, all unit tests, and the Playwright flows with axe for the annotation detail (desktop and mobile).
- Automation: the categories `Checks` and `Narration`, the journeys' `Checks`, and case 207 against the mock build in Chromium, which reads the real accessible name.
- After the push, `Record-Tests.ps1` records the tests that use the changed page object, and its table goes into the pull request.

### Out of scope

- The shared id of the date and the time in `ZonedDateTimeInput`.
- Pull request #305 (424-575) adds a locator next to `ValuesEditAllSwitch`. The two changes do not overlap; whichever is merged second is checked with `git merge-tree`.
