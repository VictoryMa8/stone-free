import '@fontsource-variable/bricolage-grotesque'
import '@fontsource-variable/inter'
import './theme/nuxt-ui.css'
import './theme/preference'

import ui from '@nuxt/ui/vue-plugin'
import { createApp } from 'vue'
import App from './App.vue'
import { router } from './router'

createApp(App)
  .use(ui)
  .use(router)
  .mount('#app')
