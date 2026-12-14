import { watch } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import { api, ApiError, sessionLost } from './api'

export const pageRoutes = [
  {
    path: '/budget',
    name: 'budget',
    component: () => import('./budget/BudgetPage.vue'),
    meta: { title: 'Budget', icon: 'i-lucide-wallet' },
  },
  {
    path: '/transactions',
    name: 'transactions',
    component: () => import('./ledger/LedgerPage.vue'),
    meta: { title: 'Transactions', icon: 'i-lucide-receipt-text' },
  },
  {
    path: '/accounts',
    name: 'accounts',
    component: () => import('./accounts/AccountsPage.vue'),
    meta: { title: 'Accounts', icon: 'i-lucide-landmark' },
  },
  {
    path: '/settings',
    name: 'settings',
    component: () => import('./settings/SettingsPage.vue'),
    meta: { title: 'Settings', icon: 'i-lucide-settings' },
  },
]

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', redirect: '/budget' },
    ...pageRoutes,
    {
      path: '/sign-in',
      name: 'sign-in',
      component: () => import('./signin/SignInPage.vue'),
      meta: { title: 'Sign In', public: true },
    },
    {
      path: '/design',
      name: 'gallery',
      component: () => import('./gallery/Gallery.vue'),
      meta: { title: 'Design Gallery', public: true },
    },
    { path: '/:pathMatch(.*)*', redirect: '/budget' },
  ],
  scrollBehavior(to, from, savedPosition) {
    if (savedPosition) return savedPosition
    if (to.hash) return { el: to.hash }
    if (to.path !== from.path) return { top: 0 }
  },
})

let signedIn = false

/** Call after sign-out so the next navigation checks the session again. */
export function forgetSession() {
  signedIn = false
}

router.beforeEach(async (to) => {
  if (to.meta.public || signedIn) return true
  try {
    await api('session')
    signedIn = true
    sessionLost.value = false
    return true
  } catch (cause) {
    if (cause instanceof ApiError && cause.status === 401) return { name: 'sign-in', query: { returnTo: to.fullPath } }
    // Let the page show its own error if the API is unreachable.
    return true
  }
})

router.afterEach((to, _, failure) => {
  if (!failure) document.title = `${to.meta.title ?? 'Stone Free'} · Stone Free`
})

watch(sessionLost, (lost) => {
  const route = router.currentRoute.value
  if (!lost || route.meta.public) return
  signedIn = false
  void router.replace({ name: 'sign-in', query: { returnTo: route.fullPath } })
})
