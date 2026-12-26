import { createPinia } from 'pinia'
import './styles/jingjing.css'
import { createApp } from 'vue'
import { router } from '@/router'
import App from './App.vue'
import './styles/tokens.css'
import './styles/base.css'

createApp(App).use(createPinia()).use(router).mount('#app')
