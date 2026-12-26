import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { clearLocalStorageSave } from '@/systems/save/saveManager'
import { useGameStore } from '@/stores/game'

async function advanceToChoice(game: ReturnType<typeof useGameStore>) {
  for (let step = 0; step < 20 && game.node?.type !== 'choice'; step += 1) {
    await game.advance()
  }
  expect(game.node?.type).toBe('choice')
}

describe('交互式序章', () => {
  beforeEach(() => {
    clearLocalStorageSave()
    setActivePinia(createPinia())
  })

  it('玩家可以自由听完三件旧物，再关灯进入第一场', async () => {
    const game = useGameStore()
    await game.startNewGame()
    expect(game.sceneId).toBe('scene_00_prologue')

    await advanceToChoice(game)
    expect(game.node?.id).toBe('scene_00_prologue.investigate_hub')
    expect(game.availableOptions.map((option) => option.id)).toEqual([
      'listen_clock',
      'listen_cup',
      'listen_lamp',
      'leave',
    ])

    await game.choose('listen_clock')
    await advanceToChoice(game)
    expect(game.choicesMade).toContain('scene_00_prologue.investigate_hub:listen_clock')
    expect(game.availableOptions.map((option) => option.id)).not.toContain('listen_clock')

    await game.choose('listen_cup')
    await advanceToChoice(game)
    await game.choose('listen_lamp')
    await advanceToChoice(game)
    expect(game.availableOptions.map((option) => option.id)).toEqual(['leave'])

    await game.choose('leave')
    for (let step = 0; step < 20 && game.sceneId === 'scene_00_prologue'; step += 1) {
      if (game.node?.type === 'checkpoint') {
        expect(game.savedCheckpoint?.id).toBe('checkpoint_00')
      }
      await game.advance()
    }

    expect(game.sceneId).toBe('scene_01_arrival')
    expect(game.node?.id).toBe('scene_01_arrival.open')
  })
})
