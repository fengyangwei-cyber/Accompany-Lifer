import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it } from 'vitest'
import { reactive } from 'vue'
import DialogueBox from '@/components/dialogue/DialogueBox.vue'
import { createPinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import OfficePage from '@/app/views/OfficePage.vue'
import WorkbenchPage from '@/app/views/WorkbenchPage.vue'
import { routes } from '@/router'
import { clearLocalStorageSave } from '@/systems/save/saveManager'
import { useAudioStore } from '@/stores/audio'
import { useGameStore } from '@/stores/game'
import { useSettingsStore } from '@/stores/settings'

beforeEach(() => {
  clearLocalStorageSave()
})

it('同一节点修订台词时，底部对白随文本更新', async () => {
  const pinia = createPinia()
  useSettingsStore(pinia).setMuted(true)
  const node = reactive({
    type: 'dialogue' as const, id: 'test.reply', speaker: '主理人', text: '可以。你想修哪里？',
  })
  const box = mount(DialogueBox, { props: { node }, global: { plugins: [pinia] } })
  await box.trigger('click')
  expect(box.get('.dialogue-box__text').text()).toBe(node.text)
  node.text = '能修。先过来，灯底下亮些。哪儿坏了？'
  await flushPromises()
  await box.trigger('click')
  expect(box.get('.dialogue-box__text').text()).toBe(node.text)
  box.unmount()
})

it('系统旁白会显示 lines 中的提醒，而不是只显示标题', async () => {
  const pinia = createPinia()
  useSettingsStore(pinia).setMuted(true)
  const node = reactive<{
    type: 'narration'
    id: string
    variant: 'system'
    title: string
    lines: string[]
  }>({
    type: 'narration',
    id: 'test.time-reminder',
    variant: 'system',
    title: '时间提醒',
    lines: ['12:40 到站', '11:30 出门'],
  })
  const box = mount(DialogueBox, { props: { node }, global: { plugins: [pinia] } })

  await box.trigger('click')
  expect(box.get('.dialogue-box__text').text()).toContain('12:40 到站')
  expect(box.get('.dialogue-box__text').text()).toContain('11:30 出门')
  box.unmount()
})

async function setupOffice(voiceEnabled = true) {
  const pinia = createPinia()
  useSettingsStore(pinia).voiceEnabled = voiceEnabled
  const router = createRouter({ history: createMemoryHistory(), routes })
  await router.push('/office')
  await router.isReady()
  const game = useGameStore(pinia)
  await game.startNewGame()
  await finishPrologue(game)

  const wrapper = mount(OfficePage, {
    global: { plugins: [pinia, router] },
  })
  await flushPromises()
  return { wrapper, router, game, pinia }
}

async function finishPrologue(game: ReturnType<typeof useGameStore>) {
  for (let step = 0; step < 40 && game.sceneId === 'scene_00_prologue'; step += 1) {
    if (game.node?.type === 'choice') {
      await game.choose('leave')
    } else {
      await game.advance()
    }
  }
  expect(game.sceneId).toBe('scene_01_arrival')
}

/**
 * 模拟玩家点击推进，直到 predicate 成立或步数耗尽。
 * 演出行为：对话框有打字机（第一击跳过打字、第二击推进），
 * 舞台指示与线索卡为单击推进。
 */
async function advanceUntil(
  wrapper: ReturnType<typeof mount>,
  predicate: () => boolean,
  maxSteps = 80,
): Promise<boolean> {
  for (let step = 0; step < maxSteps; step += 1) {
    if (predicate()) {
      return true
    }

    const box = wrapper.find('.dialogue-box')
    if (box.exists()) {
      await box.trigger('click')
      await flushPromises()
      // 打字机进行中（提示为"点击跳过"）时再击一次完成推进
      const hint = wrapper.find('.dialogue-box__hint')
      if (hint.exists() && hint.text().includes('跳过')) {
        await wrapper.find('.dialogue-box').trigger('click')
        await flushPromises()
      }
      continue
    }

    const narration = wrapper.find('.stage-narration')
    if (narration.exists()) {
      await narration.trigger('click')
      await flushPromises()
      continue
    }

    break
  }
  return predicate()
}

describe('/office 与 /workbench 界面接线', () => {
  it('关闭配音后台词还在逐字显示时，第一次鼠标点击只补全当前句，不误跳到下一位说话人', async () => {
    const { wrapper, game } = await setupOffice(false)

    for (let step = 0; step < 4 && !wrapper.find('.dialogue-box').exists(); step += 1) {
      const stageNarration = wrapper.find('.stage-narration')
      if (stageNarration.exists()) {
        await stageNarration.trigger('click')
        await flushPromises()
      }
    }

    const box = wrapper.get('.dialogue-box')
    expect(box.get('.dialogue-box__hint').text()).toContain('点击跳过')
    const nodeBeforeClick = game.nodeId

    box.element.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }))
    await flushPromises()

    expect(game.nodeId).toBe(nodeBeforeClick)
    expect(box.get('.dialogue-box__hint').text()).toContain('继续')

    box.element.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }))
    await flushPromises()
    expect(game.nodeId).not.toBe(nodeBeforeClick)
  })

  it('/office 推进第一场：对话 → 选择 1-1 → 线索 0 → 线索册更新', async () => {
    const { wrapper, game } = await setupOffice()

    expect(wrapper.text()).toContain('第一场 雨夜来客')
    expect(wrapper.get('.stage-narration').text()).toContain('把台灯转向门口')

    await advanceUntil(wrapper, () => wrapper.findAll('.choice-option').length > 0)

    expect(wrapper.findAll('.choice-option')).toHaveLength(2)
    const askMore = wrapper
      .findAll('.choice-option')
      .find((button) => button.text().includes('出校门时的样子'))
    expect(askMore).toBeDefined()
    await askMore!.trigger('click')
    await flushPromises()

    expect(game.variables.intervene).toBe('高')
    expect(game.node?.id).toBe('scene_01_arrival.inquiry_01')

    await advanceUntil(wrapper, () => wrapper.find('.clue-card').exists())

    expect(wrapper.find('.clue-card').text()).toContain('委托背景')
    expect(game.clueIds).toContain('clue_00')
    expect(wrapper.text()).toContain('已收录 1 / 19')
    expect(wrapper.get('.clue-item__name').text()).toBe('委托背景')
    expect(wrapper.findAll('.clue-book__index button:disabled')).toHaveLength(18)
    game.clueIds.push('clue_01')
    await flushPromises()
    await wrapper.get('.clue-book__index button[aria-label^="1 ·"]').trigger('click')
    expect(wrapper.get('.clue-item__name').text()).toBe('七处修理痕迹')
    expect(game.node?.id).toBe('scene_01_arrival.clue_00_background')
  })

  it('/workbench 展示第二场检查进度与四条线索入口', async () => {
    const pinia = createPinia()
    const router = createRouter({ history: createMemoryHistory(), routes })
    const game = useGameStore(pinia)
    await game.startNewGame()

    for (let step = 0; step < 120; step += 1) {
      if (game.node?.id === 'scene_02_inspection.inspection_hub') {
        break
      }
      if (game.node?.type === 'choice') {
        await game.choose(game.availableOptions[0]!.id)
      } else {
        await game.advance()
      }
    }
    expect(game.node?.id).toBe('scene_02_inspection.inspection_hub')

    await router.push('/workbench')
    await router.isReady()
    const wrapper = mount(WorkbenchPage, {
      global: { plugins: [pinia, router] },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('第二场 初次检查')
    expect(wrapper.text()).toContain('检查进度')
    expect(wrapper.findAll('.progress-pip')).toHaveLength(5)
    expect(wrapper.findAll('.progress-pip--done')).toHaveLength(0)
    expect(wrapper.findAll('.choice-option')).toHaveLength(4)
    // 四条基础线索未检查前，"残缺声音"入口尚未出现
    expect(wrapper.text()).not.toContain('戴上手套，握住断骨，听听看')

    const repairButton = wrapper
      .findAll('.choice-option')
      .find((button) => button.text().includes('检查伞骨'))
    expect(repairButton).toBeDefined()
    await repairButton!.trigger('click')
    await flushPromises()

    await advanceUntil(wrapper, () => wrapper.find('.clue-card').exists())

    expect(wrapper.find('.clue-card').text()).toContain('七处修理痕迹')
    expect(game.clueIds).toContain('clue_01')
    expect(wrapper.findAll('.progress-pip--done')).toHaveLength(1)
    expect(wrapper.text()).toContain('已收录 1 / 19')
    expect(wrapper.get('.clue-item__name').text()).toBe('七处修理痕迹')
  })

  it('剧情页静音按钮同步更新设置状态，供标题页设置面板继续显示', async () => {
    const { wrapper, pinia } = await setupOffice()
    const audio = useAudioStore(pinia)
    const settings = useSettingsStore(pinia)

    await wrapper.get('button[aria-label="一键静音"]').trigger('click')
    expect(settings.muted).toBe(true)
    expect(audio.muted).toBe(true)
    expect(wrapper.get('button[aria-label="取消静音"]').attributes('aria-label')).toBe('取消静音')

    await wrapper.get('button[aria-label="取消静音"]').trigger('click')
    expect(settings.muted).toBe(false)
    expect(audio.muted).toBe(false)
  })
})
