import type { RouteRecordRaw, RouterScrollBehavior } from 'vue-router'
import { createRouter, createWebHistory } from 'vue-router'
import ArchivePage from '@/app/views/ArchivePage.vue'
import EndingPage from '@/app/views/EndingPage.vue'
import InvestigationPage from '@/app/views/InvestigationPage.vue'
import MemoryPage from '@/app/views/MemoryPage.vue'
import MessagePage from '@/app/views/MessagePage.vue'
import OfficePage from '@/app/views/OfficePage.vue'
import RecommitPage from '@/app/views/RecommitPage.vue'
import RestorePage from '@/app/views/RestorePage.vue'
import ScreenPlaceholder from '@/app/views/ScreenPlaceholder.vue'
import TitlePage from '@/app/views/TitlePage.vue'
import WorkbenchPage from '@/app/views/WorkbenchPage.vue'

declare module 'vue-router' {
  interface RouteMeta {
    title: string
    purpose: string
  }
}

export const screens: RouteRecordRaw[] = [
  {
    path: '/',
    name: 'title',
    component: TitlePage,
    meta: { title: '标题页', purpose: '进入游戏、继续存档、查看图鉴' },
  },
  {
    path: '/office',
    name: 'office',
    component: OfficePage,
    meta: { title: '事务所主界面', purpose: '承载日常对话与委托卡' },
  },
  {
    path: '/workbench',
    name: 'workbench',
    component: WorkbenchPage,
    meta: { title: '工作台', purpose: '检查旧伞、放大细节、解锁线索' },
  },
  {
    path: '/investigation',
    name: 'investigation',
    component: InvestigationPage,
    meta: { title: '调查选择', purpose: '选择 A/B/C 三条调查路线' },
  },
  {
    path: '/memory',
    name: 'memory',
    component: MemoryPage,
    meta: { title: '记忆场景', purpose: '播放童年记忆与 A 线片段' },
  },
  {
    path: '/clue-book',
    name: 'clue-book',
    component: ScreenPlaceholder,
    meta: { title: '线索册', purpose: '管理已获得证据' },
  },
  {
    path: '/restore',
    name: 'restore',
    component: RestorePage,
    meta: { title: '南站还原板', purpose: '用声音和位置还原真相' },
  },
  {
    path: '/recommit',
    name: 'recommit',
    component: RecommitPage,
    meta: { title: '委托修正', purpose: '显示阿倾的新委托' },
  },
  {
    path: '/message',
    name: 'message',
    component: MessagePage,
    meta: { title: '消息拼句器', purpose: '组合第六场发送内容' },
  },
  {
    path: '/ending',
    name: 'ending',
    component: EndingPage,
    meta: { title: '结局卡', purpose: '呈现结局、委托记录、图鉴解锁' },
  },
  {
    path: '/archive',
    name: 'archive',
    component: ArchivePage,
    meta: { title: '档案页', purpose: '展示通关记录与缺失线索' },
  },
]

export const routes: RouteRecordRaw[] = [
  ...screens,
  { path: '/:pathMatch(.*)*', redirect: '/' },
]

export const scrollBehavior: RouterScrollBehavior = (to, _from, savedPosition) => {
  if (savedPosition) {
    return savedPosition
  }
  if (to.hash) {
    return { el: to.hash, behavior: 'smooth' }
  }
  return { top: 0 }
}

export const router = createRouter({
  history: createWebHistory(import.meta.env.BASE_URL),
  routes,
  scrollBehavior,
})
