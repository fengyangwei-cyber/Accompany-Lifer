import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { clearGallery, clearLocalStorageSave } from '@/systems/save/saveManager'
import { useGameStore } from '@/stores/game'

type GameStore = ReturnType<typeof useGameStore>

function createGame(): GameStore {
  const pinia = createPinia()
  setActivePinia(pinia)
  return useGameStore()
}

async function advanceTo(game: GameStore, nodeId: string, maxSteps = 300) {
  for (let step = 0; step < maxSteps; step += 1) {
    if (game.node?.id === nodeId) {
      return
    }
    if (game.node?.type === 'choice') {
      await game.choose(game.availableOptions[0]!.id)
    } else {
      await game.advance()
    }
  }
  throw new Error(`未到达节点 ${nodeId}，当前：${game.node?.id ?? '无'}`)
}

beforeEach(() => {
  clearLocalStorageSave()
  clearGallery()
})

describe('第三场调查入口 hub：自由顺序、可重复进入、状态显示', () => {
  it('hub 显示 A/B/C 的未完成状态，完成后变为已完成，重复进入走回顾分支', async () => {
    const game = createGame()
    await game.startNewGame()
    await advanceTo(game, 'scene_03_investigation.hub')

    expect(game.availableOptions.map((option) => option.id)).toEqual([
      'enter_a',
      'enter_b',
      'enter_c',
      'finish',
    ])
    expect(game.optionStatuses.enter_a).toEqual({ done: false, label: '未完成' })
    expect(game.optionStatuses.enter_b).toEqual({ done: false, label: '未完成' })
    expect(game.optionStatuses.enter_c).toEqual({ done: false, label: '未完成' })

    // 先走 A 线
    await game.choose('enter_a')
    expect(game.node?.id).toBe('scene_03_investigation_a.open')
    await advanceTo(game, 'scene_03_investigation_a.choice_a1_hub')

    // A-1：还没尝试任何偏向时，不能直接“继续听下去”
    expect(game.availableOptions.map((option) => option.id)).toEqual([
      'lean_xiaoman',
      'lean_guoping',
      'lean_middle',
    ])

    // 尝试“撑在中间”→ 认知修正 +1，返回选择后可以继续
    await game.choose('lean_middle')
    expect(game.variables.cognition).toBe(1)
    expect(game.node?.id).toBe('scene_03_investigation_a.reaction_lean_middle')
    await game.advance()
    expect(game.node?.id).toBe('scene_03_investigation_a.choice_a1_hub')
    expect(game.availableOptions.map((option) => option.id)).toEqual([
      'lean_xiaoman',
      'lean_guoping',
      'continue',
    ])

    await game.choose('continue')
    await advanceTo(game, 'scene_03_investigation_a.choice_a2_hidden')
    expect(game.clueIds).toContain('clue_A1')

    // 只走到“先到这里”，不应解锁隐藏线索 clue_A2
    await game.choose('stop_here')
    await advanceTo(game, 'scene_03_investigation_a.choice_a3_response')
    expect(game.clueIds).not.toContain('clue_A2')

    await game.choose('she_is_28')
    expect(game.variables.cognition).toBe(2)
    await advanceTo(game, 'scene_03_investigation_a.return_hub')
    await game.choose('return')

    // 回到事务所 hub：A 显示已完成，B/C 仍未完成
    await advanceTo(game, 'scene_03_investigation.hub')
    expect(game.optionStatuses.enter_a).toEqual({ done: true, label: '已完成' })
    expect(game.optionStatuses.enter_b).toEqual({ done: false, label: '未完成' })
    expect(game.optionStatuses.enter_c).toEqual({ done: false, label: '未完成' })

    // 再次进入已完成的 A 线 → 进入回顾分支，不重复触发状态与线索
    const cluesBefore = [...game.clueIds].sort()
    const cognitionBefore = game.variables.cognition
    await game.choose('enter_a')
    expect(game.node?.id).toBe('scene_03_investigation_a.recap')
    expect([...game.clueIds].sort()).toEqual(cluesBefore)
    expect(game.variables.cognition).toBe(cognitionBefore)
    await advanceTo(game, 'scene_03_investigation_a.recap_return')
    await game.choose('return')
    await advanceTo(game, 'scene_03_investigation.hub')

    // 可以跳过 B/C 直接结束调查 → 存档点 ③ → 第四场
    await game.choose('finish')
    expect(game.node?.id).toBe('scene_03_investigation.checkpoint_03')
    expect(game.lastSavedAt).not.toBeNull()
    await game.advance()
    expect(game.sceneId).toBe('scene_04_restore')
    expect(game.node?.id).toBe('scene_04_restore.open')
  })

  it('A-2 选择“再往深处看看”才解锁隐藏线索 clue_A2（深夜练伞）', async () => {
    const game = createGame()
    await game.startNewGame()
    await advanceTo(game, 'scene_03_investigation.hub')
    await game.choose('enter_a')
    await advanceTo(game, 'scene_03_investigation_a.choice_a1_hub')

    await game.choose('lean_xiaoman')
    await advanceTo(game, 'scene_03_investigation_a.choice_a1_hub')
    await game.choose('continue')
    await advanceTo(game, 'scene_03_investigation_a.choice_a2_hidden')

    await game.choose('dive_deeper')
    await advanceTo(game, 'scene_03_investigation_a.clue_a2')
    expect(game.clueIds).toContain('clue_A2')
  })
})
