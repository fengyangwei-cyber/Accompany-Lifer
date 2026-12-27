import { mount } from '@vue/test-utils'
import { createPinia } from 'pinia'
import { nextTick } from 'vue'
import { afterEach, expect, it, vi } from 'vitest'
import DialogueBox from '@/components/dialogue/DialogueBox.vue'
import { useSettingsStore } from '@/stores/settings'

afterEach(() => vi.unstubAllGlobals())

function setup(voiceBlocked = false) {
  const frames = new Map<number, FrameRequestCallback>()
  let id = 0
  vi.stubGlobal('requestAnimationFrame', (cb: FrameRequestCallback) => {
    frames.set(++id, cb)
    return id
  })
  vi.stubGlobal('cancelAnimationFrame', (n: number) => frames.delete(n))
  const paint = () => {
    const batch = [...frames.values()]
    frames.clear()
    batch.forEach(cb => cb(0))
  }
  const played: string[] = []
  vi.stubGlobal('Audio', class {
    constructor(public src: string) {}
    addEventListener() {}
    play() { played.push(this.src); return Promise.resolve() }
    pause() {}
  })
  const pinia = createPinia()
  const node = { type: 'dialogue' as const, id: 'scene_00_prologue.shop', speaker: '主理人', text: '欢迎来店里。' }
  const box = mount(DialogueBox, { props: { node, voiceBlocked }, global: { plugins: [pinia] } })
  return { box, node, paint, played, settings: useSettingsStore(pinia) }
}

it('配音前已呈现整句，幕间与第一帧不抢读', async () => {
  const { box, node, paint, played } = setup(true)
  expect(box.get('.dialogue-box__text').text()).toBe(node.text)
  paint(); paint()
  expect(played).toHaveLength(0)
  await box.setProps({ voiceBlocked: false })
  paint()
  expect(played).toHaveLength(0)
  paint()
  expect(played).toHaveLength(1)
  box.unmount()
})

it('快速翻页只播放当前句，静音和卸载都取消待播内容', async () => {
  const { box, node, paint, played, settings } = setup()
  paint()
  await box.setProps({ node: { ...node, id: 'scene_00_prologue.shop_desk' } })
  paint(); paint()
  expect(played).toHaveLength(1)
  expect(played[0]).toContain('shop_desk.mp3')
  await box.setProps({ node })
  settings.setMuted(true)
  await nextTick()
  paint(); paint()
  expect(played).toHaveLength(1)
  settings.setMuted(false)
  await box.setProps({ node: { ...node, id: 'scene_00_prologue.shop_desk' } })
  box.unmount()
  paint(); paint()
  expect(played).toHaveLength(1)
})
