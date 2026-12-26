import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import TitlePage from '@/app/views/TitlePage.vue'
import { routes } from '@/router'
import { createInitialVariables } from '@/systems/narrative/stateMutator'
import { clearLocalStorageSave, saveToLocalStorage } from '@/systems/save/saveManager'
import { useAudioStore } from '@/stores/audio'
import { useGameStore } from '@/stores/game'

async function mountTitlePage() {
  const pinia = createPinia()
  const router = createRouter({ history: createMemoryHistory(), routes })
  await router.push('/')
  await router.isReady()
  const wrapper = mount(TitlePage, {
    global: { plugins: [pinia, router] },
  })
  await flushPromises()
  return { wrapper, router, game: useGameStore(pinia), audio: useAudioStore(pinia) }
}

describe('标题页', () => {
  beforeEach(() => {
    clearLocalStorageSave()
  })

  it('渲染标题与主菜单入口，无存档时禁用继续游戏', async () => {
    const { wrapper, audio } = await mountTitlePage()

    expect(wrapper.get('h1').text()).toBe('万物告白事务所')
    expect(wrapper.text()).toContain('偏向你的伞')
    expect(wrapper.text()).toContain('开始游戏')
    expect(wrapper.text()).toContain('旧物替他们记得')
    expect(wrapper.text()).toContain('旧物会开口')
    expect(wrapper.text()).toContain('记忆会偏听')
    expect(audio.bgmTrack).toBe('title')

    const continueButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('继续游戏'))
    expect(continueButton).toBeDefined()
    expect(continueButton!.attributes('disabled')).toBeDefined()
    expect(continueButton!.text()).toContain('暂无存档')
  })

  it('点击“开始游戏”先进入交互式序章并跳转到 /office', async () => {
    const { wrapper, router, game } = await mountTitlePage()

    const startButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('开始游戏'))
    expect(startButton).toBeDefined()
    await startButton!.trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.path).toBe('/office')
    expect(game.sceneId).toBe('scene_00_prologue')
    expect(game.node?.id).toBe('scene_00_prologue.world_rule')
  })

  it('有存档时可以“继续游戏”，恢复到存档点 ①', async () => {
    saveToLocalStorage({
      version: 'v0.1',
      created_at: new Date(2026, 11, 26, 12, 0, 0).toISOString(),
      current_scene: 'scene_01_arrival',
      current_node: 'scene_01_arrival.checkpoint_01',
      variables: createInitialVariables(),
      clues: [],
      restore_state: { placed_cards: {}, played_audios: [] },
      endings_unlocked: [],
      choices_made: [],
      visited_scenes: ['scene_01_arrival'],
    })

    const { wrapper, router, game } = await mountTitlePage()
    const continueButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('继续游戏'))
    expect(continueButton).toBeDefined()
    expect(continueButton!.attributes('disabled')).toBeUndefined()
    expect(continueButton!.text()).toContain('继续游戏 · 12/26')

    await continueButton!.trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.path).toBe('/office')
    expect(game.node?.id).toBe('scene_01_arrival.checkpoint_01')
    expect(game.savedCheckpoint?.label).toContain('存档点 ①')
  })
})
