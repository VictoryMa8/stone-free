const wholeDollars = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 0 })
const withCents = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', minimumFractionDigits: 2 })

/** Whole-dollar amounts drop the cents ($12,000). Anything else always shows two places ($14,483.10). */
export function formatMoney(cents: number) {
  return (cents % 100 === 0 ? wholeDollars : withCents).format(cents / 100)
}

/**
 * Transaction amounts follow Plaid: positive is money out, negative is money in.
 * Money in is shown with a plus sign so it reads differently from spending without relying on color.
 */
export function formatTransactionAmount(cents: number) {
  return cents < 0 ? `+${formatMoney(-cents)}` : formatMoney(cents)
}
