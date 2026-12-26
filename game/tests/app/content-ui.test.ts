import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import ArchivePage from '@/app/views/ArchivePage.vue'
import EndingPage from '@/app/views/EndingPage.vue'
import MessageComposer from '@/components/dialogue/MessageComposer.vue'
import RestoreBoard from '@/components/restore-board/RestoreBoard.vue'
import TruthRehear from '@/components/scene/TruthRehear.vue'
import { routes } from '@/router'
import type { RehearingNode, RestoreNode } from '@/systems/narrative/sceneLoader'
import { getNodeById, loadScene } from '@/systems/narrative/sceneLoader'
import { clearGallery, clearLocalStorageSave } from '@/systems/save/saveManager'
import { useGameStore } from '@/stores/game'

beforeEach(() => {
  clearLocalStorageSave()
  clearGallery()
})

describe('南站还原板界面（卡片列表 + 播放顺序）', () => {
  it('按阿倾指引填入 5 张声音卡、可清空与重新填入，未取得线索的声音卡锁定', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const game = useGameStore()
    game.choicesMade.push('scene_04_restore.choice_4_1:follow_aqing')

    const scene = await loadScene('scene_04_restore')
    const restoreNode = getNodeById(scene, 'scene_04_restore.restore_first') as RestoreNode

    const wrapper = mount(RestoreBoard, {
      props: { node: restoreNode },
      global: { plugins: [pinia] },
    })
    await flushPromises()

    expect(wrapper.findAll('.sound-card')).toHaveLength(8)
    // 没有 C 线线索时，折返脚步、便利店门铃、哨声处于“线索不足”
    expect(wrapper.findAll('.sound-card--locked')).toHaveLength(3)
    expect(wrapper.findAll('.timeline__slot--filled')).toHaveLength(5)
    expect(wrapper.text()).toContain('已排入 5 / 8 张声音卡')
    expect(wrapper.text()).toContain('阿倾记得的顺序')
    expect(wrapper.text()).toContain('便利店门铃')
    expect(wrapper.text()).toContain('站台通道')

    const buttonByText = (text: string) =>
      wrapper.findAll('button').find((button) => button.text().includes(text))!

    await buttonByText('清空').trigger('click')
    expect(wrapper.findAll('.timeline__slot--filled')).toHaveLength(0)

    await buttonByText('按阿倾的指引填入').trigger('click')
    expect(wrapper.findAll('.timeline__slot--filled')).toHaveLength(5)
  })
})

describe('真相重听演出', () => {
  it('先把遗漏的声音放回原位，再显示被漏听的后半段，最后由玩家继续', async () => {
    vi.useFakeTimers()
    try {
      const pinia = createPinia()
      setActivePinia(pinia)
      const scene = await loadScene('scene_04_restore')
      const node = getNodeById(scene, 'scene_04_restore.rehear_open') as RehearingNode
      const wrapper = mount(TruthRehear, {
        props: { node },
        global: { plugins: [pinia] },
      })

      expect(wrapper.text()).toContain(node.false_memory)
      expect(wrapper.text()).not.toContain(node.closing)

      await wrapper.get('.truth-rehear__button--primary').trigger('click')
      expect(wrapper.text()).toContain('正在把遗漏的声音放回原位')
      vi.advanceTimersByTime(900)
      await flushPromises()

      expect(wrapper.classes()).toContain('truth-rehear--heard')
      expect(wrapper.text()).toContain('折返脚步')
      expect(wrapper.text()).toContain(node.closing)

      await wrapper.get('.truth-rehear__button--primary').trigger('click')
      expect(wrapper.emitted('advance')).toHaveLength(1)
    } finally {
      vi.useRealTimers()
    }
  })
})

describe('消息拼句器界面', () => {
  it('展示 7 个模块、默认组合预览与小满回复，可切换模块', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)

    const wrapper = mount(MessageComposer, {
      props: { prompt: '测试拼句', hint: '默认推荐 ①+④+⑤' },
      global: { plugins: [pinia] },
    })

    expect(wrapper.findAll('.module-card')).toHaveLength(7)
    expect(wrapper.findAll('.module-card--selected')).toHaveLength(3)
    expect(wrapper.text()).toContain('今天我不去南站接你了。锅里有汤，到家先喝一碗。到了给我打个电话。')
    expect(wrapper.text()).toContain('好。你坐着等，别一直站在窗边。')

    const injuryCard = wrapper
      .findAll('.module-card')
      .find((card) => card.text().includes('腿不太方便'))!
    await injuryCard.trigger('click')
    expect(wrapper.findAll('.module-card--selected')).toHaveLength(4)
    expect(wrapper.text()).toContain('腿不太方便，医生让少走路。')

    const clearButton = wrapper.findAll('button').find((button) => button.text() === '清空')!
    await clearButton.trigger('click')
    expect(wrapper.text()).toContain('还没有选择任何模块。')
    const submitButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('发出这条消息'))!
    expect(submitButton.attributes('disabled')).toBeDefined()
  })
})

describe('结局卡与档案页界面', () => {
  it('结局页展示结局文本与图鉴文案，档案页展示已解锁结局、灰显线索与二周目引导', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const router = createRouter({ history: createMemoryHistory(), routes })
    await router.push('/ending')
    await router.isReady()
    const game = useGameStore(pinia)

    game.endingResolution = {
      ending_id: 'ending_03',
      variant: 'standard',
      unlocked_gallery: '两人共持，居中不偏',
      ending_text_key: 'ending_03.standard',
      archive_notes: [],
      requires_confirmation: false,
    }
    game.endingsUnlocked = ['ending_03']
    game.clueIds = [
      'clue_A1',
      'clue_A2',
      'clue_C2',
      'clue_C3',
      'clue_C4',
      'clue_04',
      'clue_06',
    ]

    const endingWrapper = mount(EndingPage, {
      global: { plugins: [pinia, router] },
    })
    await flushPromises()

    expect(endingWrapper.find('.ending-card').exists()).toBe(false)
    expect(endingWrapper.get('.film .line').text()).toContain('肩膀又湿了')
    expect(endingWrapper.text()).not.toContain('结局三')
    await endingWrapper.get('.film .skip').trigger('click')
    expect(endingWrapper.get('.farewell h1').text()).toBe('雨停以后')
    await endingWrapper.get('.record').trigger('click')
    expect(endingWrapper.find('.ending-card').exists()).toBe(true)
    expect(endingWrapper.get('.ending-card__title').text()).toContain('雨停以后')
    expect(endingWrapper.text()).toContain('两人共持，居中不偏')
    expect(endingWrapper.text()).toContain('父女俩又绕到店门口')
    expect(endingWrapper.text()).toContain('雨停后的门槛')
    expect(endingWrapper.text()).toContain('挂钟照常走着')
    expect(endingWrapper.text()).toContain('委托以“关系修复进行中”结案')

    await router.push('/archive')
    const archiveWrapper = mount(ArchivePage, {
      global: { plugins: [pinia, router] },
    })
    await flushPromises()

    expect(archiveWrapper.findAll('.gallery-card')).toHaveLength(5)
    expect(archiveWrapper.findAll('.gallery-card--locked')).toHaveLength(4)
    const unlockedCard = archiveWrapper.get('[data-ending-id="ending_03"]')
    expect(unlockedCard.text()).toContain('两人共持，居中不偏')
    expect(unlockedCard.text()).toContain('伞的第三种归宿')
    expect(archiveWrapper.text()).toContain('若让他们听完彼此在南站的后半段，也许会有不同。')
    expect(archiveWrapper.findAll('.archive-clue')).toHaveLength(19)
    expect(archiveWrapper.findAll('.archive-clue--locked')).toHaveLength(12)
    expect(archiveWrapper.text()).toContain('仍有未听完的话')
    expect(archiveWrapper.find('.item-story').exists()).toBe(true)
    expect(archiveWrapper.text()).toContain('它当时相信的版本')
    expect(archiveWrapper.text()).toContain('它当时漏听的后半句')
    expect(archiveWrapper.text()).toContain('爱藏在什么地方')
    expect(archiveWrapper.text()).toContain('这次留下的修复痕迹 · 保留旧痕')

    game.variables.repair_style = '全新'
    await flushPromises()
    expect(archiveWrapper.text()).toContain('这次留下的修复痕迹 · 全新')
    expect(archiveWrapper.text()).toContain('表面看不出旧伤')
  })
})
