# Own Names for the Controls of the Values Editor

## Overview

This review covers the fix of [424-596](https://linear.app/424fun/issue/424-596/admin-ui-a-screen-reader-reads-the-switch-edit-all-as-jsonyaml-as). The switch "Edit all as JSON/YAML" of the annotation form now has its visible label as its accessible name, and a click on the field's label "Values" no longer toggles it. The rows and the switch are together a group with the name "Values". The change was delivered in one phase, as planned in [the spec](../2026-12-31%20Own%20Names%20for%20the%20Controls%20of%20the%20Values%20Editor.md), with two additions that a review of the change asked for (section 5).

## What Was Done

1. **`ValuesEditor.vue` is one field made of many controls.** The component calls `useFormField(undefined, { bind: false })`, as `URadioGroup` and `UCheckboxGroup` of Nuxt UI do. The label "Values" has no `for` any more, so it neither names nor toggles the switch, and the controls no longer share one `id`. The root element is now `role="group"` with `aria-label="Values"`, described by the field's error message.

   The issue suggested an own `id` for the switch. That does not help: Nuxt UI points the field's label to the control's own `id`, so the switch would still be named "Values". The spec has the measurements.

2. **Only the wrong key is marked as invalid.** The condition (an empty or a duplicate key) is now the function `isWrongKey`, and it sets the color, the highlight and `aria-invalid` of that key's input. Before, one empty key turned every control of the field red and invalid.

3. **Unit tests.** `test/unit/annotations/editors.test.ts` has a new `describe` that mounts the editor inside `UFormField`: the names, the two clicks, the ids, the group with and without an error, and the invalid keys. `test/unit/annotations/annotation-form-save.test.ts` checks the name and the click in the real `AnnotationForm`. They were written first, and 7 of them failed on the old code.

4. **The page object.** `ValuesEditAllSwitch` in `src/Platform/UI.Admin.Automation/src/Pages/AnnotationForm.cs` finds the switch only by the name "Edit all as JSON/YAML", and the comment about the bug is gone. No test, case text or snapshot changed.

5. **Added after a review of the change.** Three independent reviewers read the change, and two others tried to refute what they found. Two findings held:
   - The input of an empty key was invalid without its reason, because it no longer got the `aria-describedby` of the field. A wrong key is now described by its own message (`keyMessageId`): an empty key by the field's error, a duplicate key by the line "Duplicate keys: …", which has an `id` for this. The duplicate key had no such description before this change either.
   - No test covered `aria-invalid` of a duplicate key. There is one now, and it checks the reasons too.

6. **Checks.** All ran on the branch after its rebase on `main` (`dbdc3865f`), which already has pull request #305, named in the spec:

   | Check | Result |
   | --- | --- |
   | `npm run lint`, `npm run build` | pass; the 4 lint warnings are in other files |
   | `npm test` | 184 files, 3813 tests pass |
   | Playwright `annotations`, `accessibility`, `graph` and `showcase`, desktop and mobile | 305 pass, 5 skipped |
   | Admin suite `Checks`, `Narration` and `ChromiumChecks` | 359 pass |
   | Journeys `Checks` | 53 pass |
   | `AnnotationFormTests` against the mock build in Chromium, with case 207 | 8 pass |

   Case 207 found a mistake that the unit tests did not see. A line break in the template had put a space before "Duplicate keys: …", and the page object looks for a text that starts with these words. The text is on one line again. After this last correction, the unit tests, the lint, the build, `AnnotationFormTests`, the `annotations` flows and the `accessibility` tests of annotations ran again. `graph` and `showcase` did not.

   Two runs of the whole unit suite had failures in other files (1 and 9 tests, nearly all time-outs of 5 seconds) while other suites ran on the same computer. The same tests pass when the computer is not that busy.

7. **Not checked.** No screen reader was used: the names were read from the accessibility tree of Chromium. Nothing ran against a deployed admin UI.

8. **Corrections to the spec.** The controls of a row were at lines 145–187 of `ValuesEditor.vue`, not 142–186.

9. **Left as it is, as planned.** The date and the time in `ZonedDateTimeInput` still share one `id`. Their names are right.

10. **After the bot review of the pull request.** Each finding was checked against the code and the installed Nuxt UI 4.11.3, and two reviewers checked them again.
   - **Fixed:** two empty keys showed the line "Duplicate keys: " with no name behind it. This is older than this change. An empty key no longer counts as a duplicate (`duplicates` in `ValuesEditor.vue`). A new unit test covers it and failed before the fix.
   - **Refused: name the group by `labelId`.** `useFormField` of 4.11.3 does not return it, and the label of `UFormField` has no `id`.
   - **Refused: an empty key can get the wrong reason.** While a key is empty, "Value keys cannot be empty." is the only error that the field can have. The limit of 100 keys that the review names exists only as an example text in a unit test.
   - **Refused: find the switch in the tests by its name.** The first test checks this name, so it would then check nothing.
   - **Left:** `unmount()` at the end of a test, as in many other test files, and the wording of a comment.
   - **Found on the way, not fixed:** the API accepts an empty value key. An annotation stored with one opens with a red key and no text that says why, until a value is edited or the form is saved. The form did this before too.

   With the fix, all 3814 unit tests, the lint, the build, the `annotations` flows, the `accessibility` tests of annotations and the 8 `AnnotationFormTests` pass.
