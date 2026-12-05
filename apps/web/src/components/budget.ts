export type BudgetColor = 'groceries' | 'dining' | 'bills' | 'transit'

export interface BudgetCategory {
  id: string
  label: string
  color: BudgetColor
  plannedCents: number
  spentCents: number
}
