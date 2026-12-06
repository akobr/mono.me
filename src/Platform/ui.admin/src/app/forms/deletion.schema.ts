import { z } from 'zod'

/**
 * The typed confirmation of a deletion (424-390): the name of the target once more, exactly as the API checks it in
 * `confirm` (the key of an organization or a project, the name of a view). Spaces around it do not count; anything else
 * does, letter case included.
 */
export function confirmationSchema(name: string) {
  return z.object({
    confirm: z
      .string()
      .trim()
      .min(1, `Type ${name} to confirm.`)
      .refine((value) => value === name, { message: `Type ${name} exactly as it is written.` }),
  })
}

export type ConfirmationForm = z.infer<ReturnType<typeof confirmationSchema>>
