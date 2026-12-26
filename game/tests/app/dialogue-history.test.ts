import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import OfficePage from '@/app/views/OfficePage.vue'
import { routes } from '@/router'
import { clearLocalStorageSave } from '@/systems/save/saveManager'
import type { ChoiceNode, DialogueNode, NarrationNode } from '@/systems/narrative/sceneLoader'
import { useDialogueHistoryStore } from '@/stores/dialogueHistory'
import { useGameStore } from '@/stores/game'
import { useSettingsStore } from '@/stores/settings'

beforeEach(() => {
  clearLocalStorageSave()
})

describe('对话历史 store', () => {
  it('记录对白 / 旁白 / 玩家选择，连续快照不重复入列，切场清空', () => {
    setActivePinia(createPinia())
    const history = useDialogueHistoryStore()

    history.syncScene('scene_01_arrival')

    const dialogue: DialogueNode = {
      type: 'dialogue',
      id: 'scene_01_arrival.line_aqing_01',
      speaker: '阿倾',
      direction: '认真地、微微鞠躬',
      text: '请问，这里……能修伞吗？',
    }
    history.recordNode('scene_01_arrival', dialogue)
    history.recordNode('scene_01_arrival', dialogue)
    expect(history.entries).toHaveLength(1)
    expect(history.entries[0]).toMatchObject({
      kind: 'dialogue',
      speaker: '阿倾',
      tone: 'aqing',
      direction: '认真地、微微鞠躬',
      text: '请问，这里……能修伞吗？',
    })

    const narration: NarrationNode = {
      type: 'narration',
      id: 'scene_01_arrival.open',
      variant: 'stage',
      text: '我把台灯转向门口，拉开门。',
    }
    history.recordNode('scene_01_arrival', narration)
    expect(history.entries).toHaveLength(2)
    expect(history.entries[1]).toMatchObject({ kind: 'narration', speaker: '旁白', tone: 'neutral' })

    const choice: ChoiceNode = { type: 'choice', id: 'scene_01_arrival.choice_1_1', options: [] }
    history.recordChoice(choice, 'ask_more', '问问出校门时的样子')
    history.recordChoice(choice, 'ask_more', '问问出校门时的样子')
    expect(history.entries).toHaveLength(3)
    expect(history.entries[2]).toMatchObject({
      kind: 'choice',
      speaker: '我的选择',
      tone: 'choice',
      text: '问问出校门时的样子',
    })

    // 同场重复 sync 不清空；切场清空
    history.syncScene('scene_01_arrival')
    expect(history.entries).toHaveLength(3)
    history.syncScene('scene_02_inspection')
    expect(history.entries).toHaveLength(0)
  })

  it('声音碎片与配角对白保有自己的名牌与色系', () => {
    setActivePinia(createPinia())
    const history = useDialogueHistoryStore()
    history.syncScene('scene_02_inspection')

    history.recordNode('scene_02_inspection', {
      type: 'dialogue',
      id: 'frag',
      speaker: '阿倾',
      direction: '声音碎片',
      text: '……别碰那儿。',
    })
    expect(history.entries[0]).toMatchObject({
      speaker: '声音碎片 · 阿倾',
      tone: 'fragment',
      direction: undefined,
    })

    history.recordNode('scene_02_inspection', {
      type: 'dialogue',
      id: 'guest',
      speaker: '阿倾',
      displayName: '湿透的少年',
      text: '对不起……',
    })
    expect(history.entries[1]).toMatchObject({ speaker: '湿透的少年', tone: 'guest' })
  })
})

describe('对话历史面板接线', () => {
  it('header 按钮打开面板，列出本场已出现的对白，打开期间不响应推进键，Esc 关闭', async () => {
    const pinia = createPinia()
    useSettingsStore(pinia).setMuted(true)
    const router = createRouter({ history: createMemoryHistory(), routes })
    await router.push('/office')
    await router.isReady()

    const game = useGameStore(pinia)
    await game.startNewGame()
    // 推进到第一句普通对白（序章先走四段幕间题字）
    for (let step = 0; step < 12 && game.node?.type !== 'dialogue'; step += 1) {
      await game.advance()
    }
    expect(game.node?.type).toBe('dialogue')

    const wrapper = mount(OfficePage, {
      global: { plugins: [pinia, router] },
      attachTo: document.body,
    })
    await flushPromises()

    const history = useDialogueHistoryStore(pinia)
    expect(history.entries.length).toBeGreaterThan(0)

    const toggle = wrapper.get('.history-toggle')
    expect(toggle.text()).toContain('对话历史')
    await toggle.trigger('click')
    await flushPromises()

    const panel = document.body.querySelector('.dialogue-history')
    expect(panel).not.toBeNull()
    expect(panel?.textContent).toContain('对话历史')
    expect(panel?.textContent).toContain('主理人')
    expect(panel?.textContent).toContain('我在这条街上开了间修复店')

    // 历史打开时按 Enter 不应推进节点
    const nodeBefore = game.nodeId
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }))
    await flushPromises()
    expect(game.nodeId).toBe(nodeBefore)

    // Esc 关闭
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }))
    await flushPromises()
    expect(document.body.querySelector('.dialogue-history')).toBeNull()

    wrapper.unmount()
  })
})
