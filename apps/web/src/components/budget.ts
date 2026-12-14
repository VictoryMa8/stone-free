/** Category identity colors. Each maps to --sf-category-<name> in tokens.css. */
export type CategoryColor = 'ultramarine' | 'poppy' | 'teal' | 'ochre' | 'plum' | 'moss' | 'slate' | 'rose'

export interface BudgetCategory {
  id: string
  label: string
  color: CategoryColor
  plannedCents: number
  spentCents: number
}
