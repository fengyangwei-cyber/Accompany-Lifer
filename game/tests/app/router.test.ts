import { describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'
import { routes, screens, scrollBehavior } from '@/router'

const expectedNames = [
  'title',
  'office',
  'workbench',
  'investigation',
  'memory',
  'clue-book',
  'restore',
  'recommit',
  'message',
  'ending',
  'archive',
]

describe('路由骨架', () => {
  it('覆盖界面清单中的 11 个界面', () => {
    expect(screens.map((screen) => screen.name)).toEqual(expectedNames)
  })

  it('每个界面都声明标题与用途', () => {
    for (const screen of screens) {
      expect(screen.meta?.title).toBeTruthy()
      expect(screen.meta?.purpose).toBeTruthy()
    }
  })

  it('每个界面的路径都能解析到对应路由', async () => {
    const router = createRouter({ history: createMemoryHistory(), routes })
    for (const screen of screens) {
      await router.push(screen.path)
      expect(router.currentRoute.value.name).toBe(screen.name)
    }
  })

  it('未知路径回到标题页', async () => {
    const router = createRouter({ history: createMemoryHistory(), routes })
    await router.push('/not-exist')
    expect(router.currentRoute.value.name).toBe('title')
  })

  it('普通路由切换回到页首，浏览器前进后退时恢复原位置', () => {
    const target = { hash: '', query: {}, name: 'archive' }
    const source = { hash: '', query: {}, name: 'ending' }

    expect(scrollBehavior(target as never, source as never, null)).toEqual({ top: 0 })
    expect(scrollBehavior(target as never, source as never, { left: 0, top: 1086 })).toEqual({
      left: 0,
      top: 1086,
    })
  })
})
