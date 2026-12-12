import { createRouter, createWebHistory, type RouteLocationNormalized } from 'vue-router'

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
    path: '/settings',
    name: 'settings',
    alias: '/bank',
    component: () => import('./bank/SettingsPage.vue'),
    meta: { title: 'Settings', icon: 'i-lucide-settings' },
  },
]

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/',
      name: 'welcome',
      component: () => import('./welcome/WelcomePage.vue'),
      meta: { title: 'Personal Finance' },
    },
    ...pageRoutes,
    { path: '/ledger', redirect: { name: 'transactions' } },
    {
      path: '/sign-in',
      name: 'sign-in',
      component: () => import('./bank/SignInPage.vue'),
      meta: { title: 'Sign In' },
    },
    {
      path: '/design',
      name: 'gallery',
      component: () => import('./gallery/Gallery.vue'),
      meta: { title: 'Design Gallery' },
    },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
  scrollBehavior(to, from, savedPosition) {
    if (savedPosition) return savedPosition
    if (to.hash) return { el: to.hash }
    if (to.path !== from.path) return { top: 0 }
  },
})

export function signInLocation(route: RouteLocationNormalized) {
  const query = { ...route.query }
  delete query.googleSignIn
  const returnTo = router.resolve({ path: route.path, query, hash: route.hash }).fullPath
  return { name: 'sign-in', query: { returnTo, googleSignIn: route.query.googleSignIn } }
}

export function signInDestination(destination: unknown) {
  if (typeof destination !== 'string' || /[\r\n\t]/.test(destination)) return '/budget'
  const path = destination.split(/[?#]/, 1)[0]
  if (path === '/') return '/budget' + destination.slice(1)
  return pageRoutes.some(route => route.path === path || ('alias' in route && route.alias === path)) ? destination : '/budget'
}

router.afterEach((to, _, failure) => {
  if (!failure) document.title = `${to.meta.title} · Stone Free`
})
