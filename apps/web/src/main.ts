import '@fontsource-variable/eb-garamond'
import '@fontsource-variable/inter'
import './theme/nuxt-ui.css'

import ui from '@nuxt/ui/vue-plugin'
import { createApp } from 'vue'
import Gallery from './gallery/Gallery.vue'

createApp(Gallery)
  .use(ui)
  .mount('#app')
