import assert from 'node:assert/strict'
import { test } from 'node:test'
import { setTimeout as delay } from 'node:timers/promises'
import { chromium } from 'playwright'

const origin = process.env.STONE_FREE_TEST_ORIGIN ?? 'http://127.0.0.1:5080'
const password = process.env.Owner__Password
const headers = { 'X-Stone-Free': '1' }

test('owner links and reimports synthetic accounts and edits the posted ledger', async () => {
  assert.ok(password, 'Set Owner__Password to the passphrase used by the synthetic API.')
  const browser = await chromium.launch()
  try {
    const context = await browser.newContext({ viewport: { width: 360, height: 780 } })
    const page = await context.newPage()
    const pageErrors = []
    page.on('pageerror', error => pageErrors.push(error.message))
    const post = (path, data = {}) => context.request.post(origin + path, { data, headers })

    const privateResponse = await context.request.get(origin + '/api/bank')
    assert.equal(privateResponse.status(), 401)
    assert.equal(privateResponse.headers()['cache-control'], 'no-store')
    assert.equal((await post('/api/bank/import')).status(), 401)
    const privateLedger = await context.request.get(origin + '/api/ledger')
    assert.equal(privateLedger.status(), 401)
    assert.equal(privateLedger.headers()['cache-control'], 'no-store')
    assert.equal((await post('/api/ledger/annotations', { id: 'grocery', reviewed: true })).status(), 401)
    assert.equal((await post('/api/ledger/review', { id: 'grocery', reviewed: true })).status(), 401)

    await page.goto(origin)
    await page.getByRole('heading', { name: 'Design Gallery' }).waitFor()
    await page.getByRole('link', { name: 'Open Bank Connection' }).waitFor()
    const galleryConnections = page.getByRole('region', { name: 'Bank Connections' })
    for (const status of ['Queued', 'Retrying', 'Sync Overdue', 'Reconnect Needed']) {
      await galleryConnections.getByText(status, { exact: true }).waitFor()
    }
    const galleryMonths = page.getByRole('region', { name: 'Posted Transactions' }).getByRole('heading', { level: 3 })
    assert.deepEqual(await galleryMonths.allTextContents(), ['December 2026', 'November 2026'])
    await page.getByRole('table', { name: 'Transactions for November 2026' }).getByText('November market').waitFor()


    await page.keyboard.press('Tab')
    assert.equal(await page.evaluate(() => document.activeElement?.textContent?.trim()), 'Skip to content')
    await page.getByRole('link', { name: 'Connect a Bank' }).click()
    await page.getByRole('heading', { name: 'Owner sign-in' }).waitFor()
    await page.getByLabel('Owner passphrase').fill('incorrect')
    await page.getByRole('button', { name: 'Sign in' }).click()
    await page.getByRole('alert').filter({ hasText: 'passphrase was incorrect' }).waitFor()
    await page.getByLabel('Owner passphrase').fill(password)
    await page.getByRole('button', { name: 'Sign in' }).click()

    assert.equal((await context.request.post(origin + '/api/bank/link')).status(), 403)
    await page.getByRole('status').filter({ hasText: 'Ready to Connect' }).waitFor()
    const linkResponse = page.waitForResponse(response => response.url() === origin + '/api/bank/link')
    await page.getByRole('button', { name: 'Connect a Bank' }).click()
    const link = await (await linkResponse).json()
    const exchange = { publicToken: link.linkToken, attempt: link.attempt }

    const dialog = page.getByRole('dialog', { name: 'Connect the synthetic bank' })
    await dialog.waitFor()
    await page.keyboard.press('Escape')
    await dialog.waitFor({ state: 'hidden' })
    await page.waitForFunction(() => document.activeElement?.textContent?.trim() === 'Connect a Bank')

    const otherSession = await browser.newContext()
    try {
      assert.equal((await otherSession.request.post(origin + '/api/sign-in', { headers, data: { password } })).status(), 204)
      assert.equal((await otherSession.request.post(origin + '/api/bank/exchange', { headers, data: exchange })).status(), 400)
    } finally {
      await otherSession.close()
    }

    const secondLink = page.waitForResponse(response => response.url() === origin + '/api/bank/link')
    await page.getByRole('button', { name: 'Connect a Bank' }).click()
    const confirmed = await (await secondLink).json()
    await dialog.getByRole('button', { name: 'Connect sample accounts' }).click()
    await page.getByText('Import complete. 2 posted transactions stored.').waitFor()
    assert.equal((await post('/api/bank/exchange', {
      publicToken: confirmed.linkToken, attempt: confirmed.attempt,
    })).status(), 204)
    assert.equal((await post('/api/bank/exchange', exchange)).status(), 409)
    assert.equal((await post('/api/bank/link')).status(), 409)

    const table = page.getByRole('table', { name: 'Transactions' })
    await table.getByText('Corner Market').waitFor()
    await table.getByText('$49.25').waitFor()
    await table.getByText('Payroll').waitFor()
    assert.equal(await table.locator('tbody tr').count(), 2)
    await page.getByRole('listitem').filter({ hasText: 'Rainy day savings' }).getByText('0 posted').waitFor()

    const appearance = page.getByRole('button', { name: 'Appearance' })
    for (const theme of ['Dark', 'Light']) {
      await appearance.click()
      await page.getByRole('option', { name: theme }).click()
      assert.equal(await page.locator('html').getAttribute('data-theme'), theme.toLowerCase())
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    }
    await page.setViewportSize({ width: 1280, height: 900 })
    await table.getByRole('columnheader', { name: 'Account' }).waitFor()

    await verifyLedger(page, context, post, password)
    await page.getByRole('link', { name: 'Connect a Bank' }).click()
    await table.getByText('Corner Market').waitFor()

    const [first, second] = await Promise.all([post('/api/bank/import'), post('/api/bank/import')])
    for (const result of [first, second]) {
      assert.equal(result.status(), 202)
      assert.deepEqual((await result.json()).transactions.map(row => row.id).sort(), ['grocery', 'payroll'])
    }
    const importResponse = page.waitForResponse(response => response.url() === origin + '/api/bank/import')
    await page.getByRole('button', { name: 'Import transactions' }).click()
    assert.equal((await importResponse).status(), 202)
    await page.getByText('Import complete. 2 posted transactions stored.').waitFor()
    await page.reload()
    await table.getByText('Corner Market').waitFor()
    assert.equal(await table.locator('tbody tr').count(), 2)

    // Simulate the reconnect UI state while keeping Link completion and sync on the real synthetic API.
    await page.setViewportSize({ width: 360, height: 780 })
    await page.route('**/api/bank', async (route) => {
      const response = await route.fetch()
      const value = await response.json()
      value.connection.state = 'reconnect'
      await route.fulfill({ response, json: value })
    }, { times: 1 })
    await page.reload()
    const reconnect = page.getByRole('button', { name: 'Reconnect Bank' })
    await reconnect.waitFor()
    await page.getByRole('status').filter({ hasText: 'Last Successful Sync' }).waitFor()
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    await reconnect.focus()
    await page.keyboard.press('Enter')
    const reconnectDialog = page.getByRole('dialog', { name: 'Reconnect the Synthetic Bank' })
    await reconnectDialog.waitFor()
    await page.keyboard.press('Escape')
    await reconnectDialog.waitFor({ state: 'hidden' })
    await page.waitForFunction(() => document.activeElement?.textContent?.trim() === 'Reconnect Bank')
    await page.keyboard.press('Enter')
    await reconnectDialog.getByRole('button', { name: 'Reconnect Sample Accounts' }).click()
    await page.getByText('Import complete. 2 posted transactions stored.').waitFor()
    assert.equal(await table.locator('tbody tr').count(), 2)

    await page.getByRole('button', { name: 'Sign out' }).click()
    await page.getByRole('heading', { name: 'Owner sign-in' }).waitFor()
    assert.equal(await table.count(), 0)
    assert.equal((await context.request.get(origin + '/api/bank')).status(), 401)
    assert.deepEqual(pageErrors, [])
  } finally {
    await browser.close()
  }
})

async function verifyLedger(page, context, post, password) {
  await page.goto(origin + '/ledger')
  const table = page.getByRole('table', { name: 'Transactions' })
  const grocery = table.getByRole('row').filter({ hasText: 'Corner Market' })
  await grocery.getByText('$49.25').waitFor()
  await table.getByText('Payroll').waitFor()
  const banner = page.getByRole('banner')
  const signOut = banner.getByRole('button', { name: 'Sign Out' })
  await signOut.waitFor()
  const postedHeading = page.getByRole('heading', { name: 'Posted Transactions' })
  const count = page.getByRole('status').filter({ hasText: '2 Posted · USD' })
  async function checkHeaderLayout() {
    const titleRect = await postedHeading.boundingBox()
    const countRect = await count.boundingBox()
    assert.ok(titleRect.y < countRect.y + countRect.height && countRect.y < titleRect.y + titleRect.height)
    const appearanceRect = await banner.getByRole('button', { name: 'Appearance' }).boundingBox()
    const signOutRect = await signOut.boundingBox()
    assert.equal(appearanceRect.y, signOutRect.y)
    assert.ok(signOutRect.x - appearanceRect.x - appearanceRect.width <= 12)
  }
  await checkHeaderLayout()
  assert.equal(await table.evaluate(el => getComputedStyle(el.parentElement).borderTopWidth), '0px')

  for (const label of ['Description', 'Amount']) {
    const header = table.getByRole('columnheader', { name: label, exact: true })
    await header.locator('.sr-only').waitFor({ state: 'attached' })
  }
  const toastTitle = message => page.locator('[data-slot="title"]').filter({ hasText: message })

  const getLedger = query => context.request.get(origin + '/api/ledger?' + new URLSearchParams(query))
  const expectIds = async (query, ids) => {
    const response = await getLedger(query)
    assert.equal(response.status(), 200)
    assert.deepEqual((await response.json()).rows.map(row => row.id), ids)
  }

  await expectIds({ search: ' MARKET ' }, ['grocery'])
  await expectIds({ search: '%' }, [])
  await expectIds({ account: 'fixture-checking' }, ['payroll', 'grocery'])
  await expectIds({ account: 'fixture-savings' }, [])
  await expectIds({ from: '2026-12-01', through: '2026-12-01' }, ['grocery'])
  await expectIds({ from: '2026-12-03' }, ['payroll'])
  await expectIds({ category: 'uncategorized' }, ['payroll', 'grocery'])
  await expectIds({ category: 'groceries' }, [])
  await expectIds({ review: 'needs-review' }, ['payroll', 'grocery'])
  assert.equal((await getLedger({ from: '2026-12-03', through: '2026-12-01' })).status(), 400)
  assert.equal((await post('/api/ledger/annotations', { id: 'missing', reviewed: true })).status(), 404)
  assert.equal((await post('/api/ledger/annotations', {
    id: 'grocery', categoryId: 'missing', reviewed: true,
  })).status(), 400)
  assert.equal((await context.request.post(origin + '/api/ledger/annotations', {
    data: { id: 'grocery', reviewed: true },
  })).status(), 403)

  const search = page.getByRole('searchbox', { name: 'Search' })
  const account = page.getByRole('combobox', { name: 'Account' })
  const dates = page.getByRole('button', { name: /^Posted Date,/ })
  assert.equal((await account.textContent()).trim(), '')
  assert.equal((await dates.textContent()).trim(), '')

  // Hold the old result until the newer search is already displayed.
  let releaseOldSearch
  const oldSearch = new Promise(resolve => { releaseOldSearch = resolve })
  const oldSearchRoute = async route => {
    await oldSearch
    await route.fulfill({
      json: { rows: [], accounts: [], categories: [] },
    }).catch(() => {})
  }
  await page.route('**/api/ledger?search=payroll', oldSearchRoute)
  try {
    const oldRequest = page.waitForRequest(request => request.url().endsWith('/api/ledger?search=payroll'))
    await search.fill('payroll')
    await oldRequest
    await search.fill('market')
    await page.getByRole('status').filter({ hasText: '1 Posted' }).waitFor()
    assert.equal(await table.getByText('Payroll').count(), 0)
  } finally {
    releaseOldSearch()
    await page.unroute('**/api/ledger?search=payroll', oldSearchRoute)
  }

  await search.clear()
  await table.getByText('Payroll').waitFor()
  await dates.focus()
  await page.keyboard.press('Enter')
  const calendar = page.getByRole('dialog', { name: 'Posted Date' })
  const from = calendar.getByLabel('From', { exact: true })
  const through = calendar.getByLabel('Through', { exact: true })
  await from.fill('2026-12-01')
  // Native date inputs can visit each date segment before moving to the next field.
  for (let i = 0; i < 5 && !await through.evaluate(input => document.activeElement === input); i++) {
    await page.keyboard.press('Tab')
  }
  assert.equal(await through.evaluate(input => document.activeElement === input), true)
  await through.fill('2026-12-02')
  await from.fill('2026-12-03')
  await calendar.getByRole('alert').getByText('From must be on or before Through.').waitFor()
  await from.clear()
  await page.keyboard.press('Escape')
  await calendar.waitFor({ state: 'hidden' })
  await page.getByRole('list', { name: 'Active filters' }).getByText('Through Dec 2, 2026').waitFor()
  await page.getByRole('status').filter({ hasText: '1 Posted' }).waitFor()
  assert.equal(await table.getByText('Payroll').count(), 0)
  const edit = page.getByRole('button', { name: 'Edit Corner Market' })
  await edit.focus()
  await page.keyboard.press('Enter')
  const dialog = page.getByRole('dialog', { name: 'Edit Transaction' })
  await dialog.waitFor()
  await page.keyboard.press('Escape')
  await dialog.waitFor({ state: 'hidden' })
  await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Edit Corner Market')
  await page.keyboard.press('Enter')
  await dialog.getByLabel('Category', { exact: true }).click()
  const groceries = page.getByRole('option', { name: 'Groceries' })
  await groceries.locator('[data-slot="itemLeadingIcon"]').waitFor()
  await groceries.click()
  await dialog.getByRole('checkbox', { name: 'Reviewed' }).check()
  await dialog.getByRole('button', { name: 'Save Changes' }).click()
  await dialog.waitFor({ state: 'hidden' })
  await toastTitle('Changes saved for Corner Market.').waitFor()

  const importResponse = await post('/api/bank/import')
  assert.equal(importResponse.status(), 202)
  async function waitForUpdatedImport() {
    const deadline = Date.now() + 15_000
    while (Date.now() < deadline) {
      const response = await context.request.get(origin + '/api/bank')
      assert.equal(response.status(), 200)
      const bank = await response.json()
      if (bank.connection?.state === 'synced'
        && bank.transactions.find(row => row.id === 'grocery')?.amountCents === 5125) return
      await delay(250)
    }
    assert.fail('The queued import did not finish with the updated transaction.')
  }
  await waitForUpdatedImport()
  await page.reload()
  await grocery.getByText('$51.25').waitFor()
  await grocery.getByText('Groceries', { exact: true }).filter({ visible: true }).waitFor()
  await grocery.locator('[data-category="groceries"] [data-category-icon]').filter({ visible: true }).waitFor()
  await grocery.getByText('Reviewed', { exact: true }).filter({ visible: true }).waitFor()
  await grocery.getByText('December 1', { exact: true }).filter({ visible: true }).waitFor()
  await expectIds({
    search: 'market', account: 'fixture-checking', from: '2026-12-01', through: '2026-12-01',
    category: 'groceries', review: 'reviewed',
  }, ['grocery'])
  await expectIds({ category: 'uncategorized', review: 'needs-review' }, ['payroll'])

  const categoryChoices = page.getByRole('group', { name: 'Category', exact: true })
  const reviewChoices = page.getByRole('group', { name: 'Review Status', exact: true })
  const groceriesFilter = categoryChoices.getByRole('button', { name: 'Groceries' })
  await groceriesFilter.click()
  await page.getByRole('status').filter({ hasText: '1 Posted' }).waitFor()
  assert.equal(await groceriesFilter.getAttribute('aria-pressed'), 'true')
  assert.equal(await table.getByText('Payroll').count(), 0)
  await reviewChoices.getByRole('button', { name: 'Needs Review' }).click()
  await table.getByText('No transactions match these filters.').waitFor()
  await categoryChoices.getByRole('button', { name: 'All', exact: true }).click()
  await table.getByText('Payroll').waitFor()
  assert.equal(await grocery.count(), 0)
  await reviewChoices.getByRole('button', { name: 'All', exact: true }).click()
  await grocery.getByText('$51.25').waitFor()

  await page.setViewportSize({ width: 360, height: 780 })
  await page.evaluate(() => window.scrollTo(0, 0))
  await checkHeaderLayout()
  const reviewRect = await reviewChoices.boundingBox()
  const monthRect = await page.getByRole('heading', { name: 'December 2026' }).boundingBox()
  assert.ok(monthRect.y - reviewRect.y - reviewRect.height >= 24)

  const firstRow = table.getByRole('row').filter({ hasText: 'Payroll' })
  assert.ok(await firstRow.evaluate(row => row.getBoundingClientRect().bottom <= window.innerHeight))
  const alignment = await firstRow.evaluate(row => {
    const bounds = selector => row.querySelector(selector).getBoundingClientRect()
    const group = row.closest('.ledger-months').getBoundingClientRect()
    const monthText = document.createRange()
    monthText.selectNodeContents(row.closest('.ledger-month').querySelector('h3'))
    const month = monthText.getBoundingClientRect()
    const name = bounds('.transaction-description')
    const review = bounds('.transaction-meta .review-toggle [data-slot="leadingIcon"]')
    const amount = bounds('.transaction-amount')
    const edit = bounds('.transaction-mobile-actions [data-slot="label"]')
    return {
      month: (month.left + month.right - group.left - group.right) / 2,
      name: name.left - group.left,
      review: review.left - group.left,
      amount: group.right - amount.right,
      edit: group.right - edit.right,
      editGap: edit.top - amount.bottom,
    }
  })
  for (const name of ['month', 'name', 'review', 'amount', 'edit']) {
    assert.ok(Math.abs(alignment[name]) <= 1, `${name} alignment was ${alignment[name]}px`)
  }
  assert.ok(alignment.editGap <= 16, `Edit was ${alignment.editGap}px below the amount`)

  assert.ok(await categoryChoices.evaluate(group => group.scrollWidth > group.clientWidth))
  await categoryChoices.getByRole('button', { name: 'Transit' }).click()
  await table.getByText('No transactions match these filters.').waitFor()
  await categoryChoices.getByRole('button', { name: 'All', exact: true }).click()
  await grocery.getByText('$51.25').waitFor()
  const appearance = page.getByRole('button', { name: 'Appearance' })
  assert.equal((await appearance.textContent()).trim(), '')
  for (const theme of ['Dark', 'Light']) {
    await appearance.click()
    await page.getByRole('option', { name: theme }).click()
    assert.equal(await page.locator('html').getAttribute('data-theme'), theme.toLowerCase())
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    assert.ok(await table.evaluate(el => el.getBoundingClientRect().right <= window.innerWidth))
    assert.ok(await edit.evaluate(el => el.getBoundingClientRect().right <= window.innerWidth))
    await edit.click()
    await dialog.getByRole('button', { name: 'Cancel' }).click()
    await dialog.waitFor({ state: 'hidden' })
  }
  await dates.click()
  assert.ok(await calendar.evaluate(element => {
    const fields = [...element.querySelectorAll('input[type="date"]')]
    return fields.length === 2 && fields.every(field => field.getBoundingClientRect().right <= window.innerWidth)
      && element.scrollWidth <= element.clientWidth
  }))
  await through.fill('2026-11-30')
  await calendar.getByRole('button', { name: 'Clear Dates' }).click()
  await calendar.waitFor({ state: 'hidden' })
  await grocery.getByText('$51.25').waitFor()
  await account.click()
  const savings = page.getByRole('option', { name: /Rainy day savings/ })
  await savings.locator('[data-slot="itemLeadingIcon"]').waitFor()
  await savings.click()
  await table.getByText('No transactions match these filters.').waitFor()
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
  await page.getByRole('list', { name: 'Active filters' }).getByText(/Rainy day savings/).waitFor()
  await page.getByRole('button', { name: 'Clear Filters' }).click()
  await grocery.getByText('$51.25').waitFor()

  const reviewToggle = grocery.getByRole('button', { name: 'Reviewed: Corner Market' })
  assert.equal(await reviewToggle.getAttribute('aria-pressed'), 'true')
  await reviewToggle.click()
  const reviewToast = toastTitle('Corner Market marked as needing review.')
  await reviewToast.waitFor()
  assert.equal(await page.getByRole('region', { name: 'Posted Transactions' })
    .getByText('Corner Market marked as needing review.').count(), 0)
  await page.mouse.move(1, 1)
  await reviewToast.waitFor({ state: 'hidden', timeout: 7000 })
  assert.equal(await reviewToggle.getAttribute('aria-pressed'), 'false')
  await expectIds({ category: 'groceries', review: 'needs-review' }, ['grocery'])
  await page.reload()
  await reviewToggle.waitFor()
  assert.equal(await reviewToggle.getAttribute('aria-pressed'), 'false')
  await reviewToggle.click()
  await toastTitle('Corner Market marked as reviewed.').waitFor()
  await expectIds({ category: 'groceries', review: 'reviewed' }, ['grocery'])

  await signOut.click()
  await page.getByRole('heading', { name: 'Owner sign-in' }).waitFor()
  assert.equal(await table.count(), 0)
  await page.getByLabel('Owner passphrase').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await grocery.getByText('$51.25').waitFor()
}
