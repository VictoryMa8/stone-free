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
    let loadingTransactionsTitle
    page.on('pageerror', error => pageErrors.push(error.message))
    const post = (path, data = {}) => context.request.post(origin + path, { data, headers })

    assert.equal((await context.request.post(origin + '/api/sign-in', {
      data: { password }, headers: { ...headers, Origin: 'http://localhost:5199' },
    })).status(), 403)

    const privateResponse = await context.request.get(origin + '/api/bank')
    assert.equal(privateResponse.status(), 401)
    assert.equal(privateResponse.headers()['cache-control'], 'no-store')
    const budgetStatus = await context.request.get(origin + '/api/bank/status')
    assert.equal(budgetStatus.status(), 401)
    assert.equal(budgetStatus.headers()['cache-control'], 'no-store')
    const signInOptions = await context.request.get(origin + '/api/sign-in/options')
    assert.deepEqual(await signInOptions.json(), { googleSignInUrl: null })
    assert.equal((await context.request.get(origin + '/api/sign-in/google')).status(), 404)
    assert.equal((await post('/api/bank/import')).status(), 401)
    const privateLedger = await context.request.get(origin + '/api/ledger')
    assert.equal(privateLedger.status(), 401)
    assert.equal(privateLedger.headers()['cache-control'], 'no-store')
    assert.equal((await post('/api/ledger/annotations', { id: 'grocery', reviewed: true })).status(), 401)
    assert.equal((await post('/api/ledger/review', { id: 'grocery', reviewed: true })).status(), 401)

    for (const [route, endpoint, heading, status, colorScheme] of [
      ['settings', 'bank', 'Bank Connections', 'Loading bank connections…', 'dark'],
      ['transactions', 'ledger', 'Transactions', 'Loading transactions…', 'light'],
    ]) {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' })
      let releaseResponse
      const responsePending = new Promise(resolve => { releaseResponse = resolve })
      await page.route('**/api/' + endpoint, async request => {
        await responsePending
        await request.fulfill({ contentType: 'text/html', body: '<!doctype html><title>Stone Free Preview</title>' })
      }, { times: 1 })

      try {
        await page.goto(origin + '/' + route)
        const skeleton = page.locator('.sf-panel[aria-busy="true"]')
        await skeleton.getByRole('heading', { name: heading }).waitFor()
        if (route === 'transactions') {
          const title = page.getByRole('heading', { name: 'Transactions', exact: true })
          assert.equal(await title.count(), 1)
          loadingTransactionsTitle = await title.evaluate(async element => {
            await document.fonts.ready
            return { top: element.getBoundingClientRect().top, fontSize: getComputedStyle(element).fontSize }
          })
        }
        assert.equal(await page.getByRole('status').filter({ hasText: status }).count(), 1)
        assert.equal(await skeleton.locator('.placeholder').first().evaluate(element =>
          getComputedStyle(element).animationName), 'none')
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
        if (route === 'settings') await page.getByRole('button', { name: 'Appearance' }).waitFor()
      } finally {
        releaseResponse()
      }
      await page.getByRole('alert').filter({ hasText: 'Open the app from the API server.' }).waitFor()
      assert.equal(await page.locator('.sf-panel[aria-busy="true"]').count(), 0)
    }
    await page.emulateMedia({ reducedMotion: null })

    await page.goto(origin)
    const welcomeTitle = page.getByRole('heading', { name: /No ads, no subscriptions/ })
    const openStoneFree = page.getByRole('link', { name: 'Open Stone Free' })
    await welcomeTitle.waitFor()
    await page.locator('.welcome-brand svg').waitFor()
    await page.getByRole('region', { name: 'Monthly Budget Preview' }).getByText('$725 Spent').waitFor()
    assert.equal(await page.getByRole('navigation', { name: 'Stone Free' }).count(), 0)
    for (const colorScheme of ['dark', 'light']) {
      await page.emulateMedia({ colorScheme })
      await page.waitForFunction(theme => document.documentElement.dataset.theme === theme, colorScheme)
      await page.setViewportSize({ width: 320, height: 780 })
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      await openStoneFree.evaluate(link => Promise.allSettled(link.getAnimations().map(animation => animation.finished)))
      await checkControlContrast(openStoneFree)
    }
    await page.setViewportSize({ width: 360, height: 780 })
    await page.keyboard.press('Tab')
    await page.keyboard.press('Tab')
    assert.ok(await openStoneFree.evaluate(link => link === document.activeElement && link.matches(':focus-visible')))
    await page.keyboard.press('Enter')
    await page.getByRole('heading', { name: 'Owner Sign-In' }).waitFor()
    assert.equal(new URL(page.url()).searchParams.get('returnTo'), '/budget')

    await page.goto(origin + '/design')
    await page.getByRole('heading', { name: 'Design Gallery' }).waitFor()
    assert.equal(await page.title(), 'Design Gallery · Stone Free')
    const galleryBudget = page.getByRole('region', { name: 'December Budget' })
    await galleryBudget.getByText('$725 Spent').waitFor()
    await galleryBudget.getByText('$800 Planned').waitFor()
    const galleryNavigation = page.getByRole('navigation', { name: 'Stone Free' })
    assert.deepEqual(await galleryNavigation.getByRole('link').allTextContents(), ['Budget', 'Transactions', 'Settings'])
    assert.equal(await galleryNavigation.locator('[aria-current]').count(), 0)
    const categoryButtons = page.getByRole('region', { name: 'Categories' }).getByRole('button', { name: /^View .* Transactions$/ })
    await page.evaluate(() => document.fonts.ready)
    for (const width of [320, 420, 1120, 1280]) {
      await page.setViewportSize({ width, height: 780 })
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      const labelLines = await categoryButtons.locator('.category-label').evaluateAll(labels => labels.map(label => {
        const text = document.createRange()
        text.selectNodeContents(label)
        return text.getClientRects().length
      }))
      assert.deepEqual(labelLines, [1, 1, 1, 1], `Category labels at ${width}px`)
    }
    await page.setViewportSize({ width: 360, height: 780 })
    assert.equal(await page.getByRole('button', { name: 'Appearance' }).count(), 0)
    const manageBanks = page.getByRole('link', { name: 'Manage Bank Connections' })
    await manageBanks.waitFor()
    await checkControlContrast(manageBanks)
    assert.ok(await galleryBudget.evaluate(budget => {
      const button = budget.querySelector('.budget-action').getBoundingClientRect()
      const progress = budget.querySelector('.overview-track').getBoundingClientRect()
      const card = budget.querySelector('.budget-overview')
      const bodyPadding = parseFloat(getComputedStyle(card.querySelector('[data-slot="body"]')).paddingRight)
      return button.bottom >= progress.bottom - 1 &&
        Math.abs(card.getBoundingClientRect().right - button.right - bodyPadding) <= 1
    }))
    const galleryConnections = page.getByRole('region', { name: 'Bank Connections' })
    for (const status of ['Queued', 'Retrying', 'Sync Overdue', 'Reconnect Needed']) {
      await galleryConnections.getByText(status, { exact: true }).waitFor()
    }
    const galleryTransactions = page.getByRole('region', { name: 'Transactions' })
    const galleryMonths = galleryTransactions.getByRole('heading', { level: 3 })
    assert.deepEqual(await galleryMonths.allTextContents(), ['December 2026', 'November 2026'])
    await page.getByRole('table', { name: 'Transactions for November 2026' }).getByText('November market').waitFor()
    await galleryTransactions.getByRole('heading', { name: 'Transactions' }).locator('.sf-section-icon').waitFor()
    const stickyPositions = await galleryTransactions.evaluate(section => {
      const header = section.querySelector('.sf-sticky-heading')
      const bounds = section.getBoundingClientRect()
      const top = window.scrollY + bounds.top
      window.scrollTo(0, top + 100)
      const pinned = header.getBoundingClientRect().top
      window.scrollTo(0, top + bounds.height + 10)
      const afterSection = header.getBoundingClientRect().bottom
      window.scrollTo(0, 0)
      return { pinned, afterSection }
    })
    assert.ok(Math.abs(stickyPositions.pinned) <= 1)
    assert.ok(stickyPositions.afterSection <= 0)
    await page.reload()
    await page.keyboard.press('Tab')
    assert.equal(await page.evaluate(() => document.activeElement?.textContent?.trim()), 'Skip to content')
    const editPlan = galleryBudget.getByRole('button', { name: 'Edit Plan' })
    await editPlan.focus()
    await page.keyboard.press('Enter')
    const editPlanDialog = page.getByRole('dialog', { name: 'Edit Sample Plan' })
    await editPlanDialog.getByLabel('Monthly Plan').waitFor()
    await page.keyboard.press('Escape')
    await editPlanDialog.waitFor({ state: 'hidden' })
    await page.waitForFunction(() => document.activeElement?.textContent?.trim() === 'Edit Plan')
    const documentStart = await page.evaluate(() => performance.timeOrigin)
    await galleryNavigation.getByRole('link', { name: 'Settings' }).click()
    await page.getByRole('heading', { name: 'Settings', level: 1 }).waitFor()
    assert.equal(await page.title(), 'Settings · Stone Free')
    assert.equal(await galleryNavigation.getByRole('link', { name: 'Settings' }).getAttribute('aria-current'), 'page')
    assert.equal(await page.evaluate(() => performance.timeOrigin), documentStart)
    await page.goBack()
    await galleryBudget.getByText('$725 Spent').waitFor()
    assert.equal(await galleryNavigation.locator('[aria-current]').count(), 0)
    await page.goForward()
    await page.getByRole('heading', { name: 'Settings', level: 1 }).waitFor()
    assert.equal(await page.evaluate(() => performance.timeOrigin), documentStart)
    await page.getByRole('region', { name: 'Bank Connections' }).getByRole('link', { name: 'Sign In' }).waitFor()
    const appearance = page.getByRole('button', { name: 'Appearance' })
    await appearance.focus()
    await page.keyboard.press('Enter')
    await page.getByRole('option', { name: 'Dark' }).click()
    await page.goBack()
    await galleryBudget.getByText('$725 Spent').waitFor()
    assert.equal(await page.locator('html').getAttribute('data-theme'), 'dark')
    await checkControlContrast(manageBanks)
    assert.match(await galleryBudget.locator('.budget-overview').evaluate(card => getComputedStyle(card).backgroundImage), /^linear-gradient/)
    await page.getByRole('link', { name: 'Manage Bank Connections' }).click()
    await page.getByRole('heading', { name: 'Settings', level: 1 }).waitFor()
    assert.equal(await page.evaluate(() => performance.timeOrigin), documentStart)
    await page.goto(origin + '/bank?googleSignIn=failed')
    await page.getByRole('alert').filter({ hasText: 'Google sign-in could not be completed.' }).waitFor()
    assert.equal(new URL(page.url()).pathname, '/sign-in')
    assert.equal(new URL(page.url()).searchParams.get('returnTo'), '/bank')
    await galleryNavigation.getByRole('link', { name: 'Settings' }).click()
    await page.emulateMedia({ colorScheme: 'light' })
    await selectAppearance(page, 'System', 'light')
    await page.emulateMedia({ colorScheme: 'dark' })
    await page.waitForFunction(() => document.documentElement.dataset.theme === 'dark')
    await selectAppearance(page, 'Light')
    await page.getByRole('region', { name: 'Bank Connections' }).getByRole('link', { name: 'Sign In' }).click()
    await page.getByRole('heading', { name: 'Owner sign-in' }).waitFor()
    await page.getByLabel('Owner passphrase').fill('incorrect')
    await page.getByRole('button', { name: 'Sign in' }).click()
    await page.getByRole('alert').filter({ hasText: 'passphrase was incorrect' }).waitFor()
    await page.getByLabel('Owner passphrase').fill(password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    await page.getByRole('status').filter({ hasText: 'Ready to Connect' }).waitFor()
    await selectAppearance(page, 'System', 'dark')
    await galleryNavigation.getByRole('link', { name: 'Budget' }).click()
    await page.getByRole('heading', { name: 'Connect a Bank' }).waitFor()
    assert.equal(await page.title(), 'Budget · Stone Free')
    assert.equal(await galleryNavigation.getByRole('link', { name: 'Budget' }).getAttribute('aria-current'), 'page')
    assert.equal(await page.evaluate(async () => {
      await document.fonts.ready
      return [...document.fonts].some(font => font.family.includes('Bricolage Grotesque') && font.status === 'loaded')
    }), true)
    await page.setViewportSize({ width: 320, height: 780 })
    for (const colorScheme of ['dark', 'light']) {
      await page.emulateMedia({ colorScheme })
      await page.waitForFunction(theme => document.documentElement.dataset.theme === theme, colorScheme)
      const connect = page.getByRole('link', { name: 'Connect a Bank' })
      await page.keyboard.press('Tab')
      await connect.focus()
      assert.ok(await connect.evaluate(link => link.matches(':focus-visible')))
      await checkControlContrast(connect)
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    }
    await page.setViewportSize({ width: 360, height: 780 })
    await page.getByRole('link', { name: 'Connect a Bank' }).click()
    await page.getByRole('heading', { name: 'Settings', level: 1 }).waitFor()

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

    for (const theme of ['Dark', 'Light']) {
      await selectAppearance(page, theme)
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    }
    await page.setViewportSize({ width: 1280, height: 900 })
    await table.getByRole('columnheader', { name: 'Account' }).waitFor()

    await galleryNavigation.getByRole('link', { name: 'Budget' }).click()
    await page.getByRole('heading', { name: 'Monthly Plans Are Coming' }).waitFor()
    await page.getByRole('link', { name: 'View Transactions' }).click()
    await page.waitForURL(origin + '/transactions')
    await verifyLedger(page, context, post, password, loadingTransactionsTitle)
    await galleryNavigation.getByRole('link', { name: 'Settings' }).click()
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

test('mobile transaction Edit button centers its label and restores keyboard focus', async () => {
  const browser = await chromium.launch()
  try {
    const page = await browser.newPage({ reducedMotion: 'reduce' })
    page.setDefaultTimeout(10_000)
    await page.goto(origin + '/design')
    await page.evaluate(() => document.fonts.ready)
    const edit = page.getByRole('button', { name: 'Edit Oak Street Market', exact: true })
    const dialog = page.getByRole('dialog', { name: 'Edit Transaction' })
    for (const colorScheme of ['light', 'dark']) {
      await page.emulateMedia({ colorScheme })
      for (const width of [320, 414]) {
        await page.setViewportSize({ width, height: 780 })
        assert.ok(await edit.evaluate(button => {
          const bounds = button.getBoundingClientRect()
          const label = button.querySelector('[data-slot="label"]').getBoundingClientRect()
          const leftInset = label.left - bounds.left
          const rightInset = bounds.right - label.right
          return leftInset > 0 && rightInset > 0 && Math.abs(leftInset - rightInset) <= 1 &&
            bounds.width >= 44 && bounds.height >= 44
        }), `Edit label centered in a touch target at ${width}px in ${colorScheme} mode`)
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      }
      await edit.focus()
      await page.keyboard.press('Enter')
      await dialog.waitFor()
      await page.keyboard.press('Escape')
      await dialog.waitFor({ state: 'hidden' })
      await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Edit Oak Street Market')
    }
  } finally {
    await browser.close()
  }
})

test('Google and passphrase sign-in options are keyboard accessible in both themes on mobile', async () => {
  const browser = await chromium.launch()
  try {
    const page = await browser.newPage({ viewport: { width: 320, height: 780 } })
    page.setDefaultTimeout(10_000)
    await page.route('**/api/ledger', route => route.fulfill({ status: 401 }))
    await page.route('**/api/sign-in/options', route =>
      route.fulfill({ json: { googleSignInUrl: origin + '/api/sign-in/google' } }))
    await page.route('**/api/sign-in/google?*', route =>
      route.fulfill({ status: 302, headers: { location: '/transactions?googleSignIn=failed' } }))
    const google = page.getByRole('link', { name: 'Sign in with Google' })
    const disclosure = page.getByRole('button', { name: 'Use Owner Passphrase' })
    const passphrase = page.getByLabel('Owner Passphrase')

    for (const colorScheme of ['light', 'dark']) {
      await page.emulateMedia({ colorScheme })
      await page.goto(origin + '/ledger')
      await google.waitFor()
      assert.equal(await page.locator('html').getAttribute('data-theme'), colorScheme)
      assert.equal(await google.getAttribute('href'), origin + '/api/sign-in/google?returnTo=%2Ftransactions')
      const image = google.locator('img:visible')
      assert.match(await image.getAttribute('src'), new RegExp(`google-sign-in-${colorScheme}`))
      assert.ok(await image.evaluate(async img => {
        await img.decode()
        return img.naturalWidth > 0
      }))
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      await page.getByRole('heading', { name: 'Owner Sign-In', level: 1 }).focus()
      await page.keyboard.press('Tab')
      assert.ok(await google.evaluate(link => link === document.activeElement && link.matches(':focus-visible')))
      await page.keyboard.press('Tab')
      assert.ok(await disclosure.evaluate(button => button === document.activeElement && button.matches(':focus-visible')))
      assert.equal(await disclosure.getAttribute('aria-expanded'), 'false')
      await passphrase.waitFor({ state: 'hidden' })
      await page.keyboard.press('Enter')
      assert.equal(await disclosure.getAttribute('aria-expanded'), 'true')
      await passphrase.waitFor()
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      await page.keyboard.press('Tab')
      assert.ok(await passphrase.evaluate(input => input === document.activeElement))
      await page.keyboard.press('Shift+Tab')
      await page.keyboard.press('Space')
      await passphrase.waitFor({ state: 'hidden' })
      assert.equal(await disclosure.getAttribute('aria-expanded'), 'false')
      await page.keyboard.press('Shift+Tab')
      await page.keyboard.press('Enter')
      await page.getByRole('alert').filter({ hasText: 'Google sign-in could not be completed' }).waitFor()
      await disclosure.waitFor()
      await passphrase.waitFor({ state: 'hidden' })
      assert.equal(new URL(page.url()).searchParams.get('returnTo'), '/transactions')
    }

    await page.route('**/api/sign-in/options', route => route.fulfill({ json: { googleSignInUrl: null } }))
    await page.goto(origin + '/ledger')
    await passphrase.waitFor()
    assert.equal(await disclosure.count(), 0)
  } finally {
    await browser.close()
  }
})

async function selectAppearance(page, theme, expected = theme.toLowerCase()) {
  await page.getByRole('button', { name: 'Appearance' }).click()
  await page.getByRole('option', { name: theme }).click()
  assert.equal(await page.locator('html').getAttribute('data-theme'), expected)
}

async function checkControlContrast(control) {
  const ratio = await control.evaluate(element => {
    const styles = getComputedStyle(element)
    const canvas = document.createElement('canvas')
    canvas.width = canvas.height = 1
    const pixel = canvas.getContext('2d')
    function luminance(color) {
      pixel.fillStyle = color
      pixel.fillRect(0, 0, 1, 1)
      const [r, g, b] = [...pixel.getImageData(0, 0, 1, 1).data].slice(0, 3).map(channel => {
        const value = channel / 255
        return value <= .04045 ? value / 12.92 : ((value + .055) / 1.055) ** 2.4
      })
      return .2126 * r + .7152 * g + .0722 * b
    }
    const foreground = luminance(styles.color)
    const background = luminance(styles.backgroundColor)
    return (Math.max(foreground, background) + .05) / (Math.min(foreground, background) + .05)
  })
  assert.ok(ratio >= 4.5, `The link contrast was ${ratio.toFixed(2)}:1`)
}

async function verifyLedger(page, context, post, password, loadingTransactionsTitle) {
  await page.goto(origin + '/ledger')
  const table = page.getByRole('table', { name: 'Transactions' })
  const grocery = table.getByRole('row').filter({ hasText: 'Corner Market' })
  await grocery.getByText('$49.25').waitFor()
  await table.getByText('Payroll').waitFor()
  assert.equal(await page.getByRole('banner').count(), 0)
  assert.equal(await page.getByRole('button', { name: 'Sign Out' }).count(), 0)
  const postedHeading = page.getByRole('heading', { name: 'Transactions' })
  const count = page.getByRole('status').filter({ hasText: '2 Posted · USD' })
  async function checkHeaderLayout() {
    const titleRect = await postedHeading.boundingBox()
    const countRect = await count.boundingBox()
    assert.ok(titleRect.y < countRect.y + countRect.height && countRect.y < titleRect.y + titleRect.height)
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
  assert.deepEqual(await postedHeading.evaluate(element => ({
    top: element.getBoundingClientRect().top,
    fontSize: getComputedStyle(element).fontSize,
  })), loadingTransactionsTitle)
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
    const edit = bounds('.transaction-mobile-actions button')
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
  assert.equal(await page.getByRole('button', { name: 'Appearance' }).count(), 0)
  for (const theme of ['Dark', 'Light']) {
    await page.getByRole('link', { name: 'Settings' }).click()
    await selectAppearance(page, theme)
    await page.getByRole('navigation', { name: 'Stone Free' }).getByRole('link', { name: 'Transactions' }).click()
    await grocery.getByText('$51.25').waitFor()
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
  assert.equal(await page.getByRole('region', { name: 'Transactions' })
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

  await page.getByRole('link', { name: 'Settings', exact: true }).click()
  const signOut = page.getByRole('button', { name: 'Sign Out' })
  await signOut.locator('[data-slot="leadingIcon"]').waitFor()
  await signOut.focus()
  await page.keyboard.press('Enter')
  await page.getByRole('heading', { name: 'Owner sign-in' }).waitFor()
  await page.waitForFunction(() => document.activeElement?.id === 'main-content')
  await page.goto(origin + '/transactions?source=bookmark#main-content')
  await page.getByRole('heading', { name: 'Owner sign-in' }).waitFor()
  assert.equal(new URL(page.url()).searchParams.get('returnTo'), '/transactions?source=bookmark#main-content')
  assert.equal(await table.count(), 0)
  await page.getByLabel('Owner passphrase').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await grocery.getByText('$51.25').waitFor()
  assert.equal(new URL(page.url()).search + new URL(page.url()).hash, '?source=bookmark#main-content')
}
