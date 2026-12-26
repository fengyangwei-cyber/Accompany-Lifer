import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { getDefaultMessageCombo } from '@/systems/content/messageCatalog'
import { getRestorePuzzle } from '@/systems/content/restoreCatalog'
import { clearGallery, clearLocalStorageSave, loadGallery } from '@/systems/save/saveManager'
import { useGameStore } from '@/stores/game'

type GameStore = ReturnType<typeof useGameStore>
type ChoicePlan = Record<string, string | string[]>

interface DriveOptions {
  choices?: ChoicePlan
  restore?: {
    first?: 'aqing' | 'correct'
    truth?: 'correct' | 'skip'
  }
  modules?: string[]
  maxSteps?: number
  visited?: string[]
}

const A_DEEP_CHOICES: ChoicePlan = {
  'scene_03_investigation_a.choice_a1_hub': ['lean_middle', 'continue'],
  'scene_03_investigation_a.choice_a2_hidden': 'dive_deeper',
  'scene_03_investigation_a.choice_a3_response': 'she_is_28',
}

const B_GENTLE_CHOICES: ChoicePlan = {
  'scene_03_investigation_b.choice_b2': 'gentle_probe',
}

const C_GENTLE_CHOICES: ChoicePlan = {
  'scene_03_investigation_c.choice_c1': 'gentle',
  'scene_03_investigation_c.choice_c2': 'invite',
}

const C_LOW_RAPPORT_CHOICES: ChoicePlan = {
  'scene_03_investigation_c.choice_c1': 'fact_only',
  'scene_03_investigation_c.choice_c2': 'invite',
}

function createGame(): GameStore {
  const pinia = createPinia()
  setActivePinia(pinia)
  return useGameStore()
}

function takeChoice(plan: ChoicePlan | undefined, nodeId: string): string | undefined {
  const entry = plan?.[nodeId]
  if (Array.isArray(entry)) {
    return entry.shift()
  }
  return entry
}

async function driveToEnding(game: GameStore, options: DriveOptions = {}) {
  const choices: ChoicePlan = Object.fromEntries(
    Object.entries(options.choices ?? {}).map(([key, value]) => [
      key,
      Array.isArray(value) ? [...value] : value,
    ]),
  )
  const modules = options.modules ?? getDefaultMessageCombo()
  const maxSteps = options.maxSteps ?? 1200

  for (let step = 0; step < maxSteps; step += 1) {
    if (game.endingResolution) {
      return game.endingResolution
    }
    const node = game.node
    if (!node) {
      await game.advance()
      continue
    }
    options.visited?.push(node.id)

    if (node.type === 'ending') {
      if (!game.endingResolution) {
        throw new Error('到达结局节点但没有生成结局解析结果')
      }
      return game.endingResolution
    }

    if (node.type === 'choice' || node.type === 'action') {
      const optionId = takeChoice(choices, node.id) ?? game.availableOptions[0]?.id
      if (!optionId) {
        throw new Error(`节点 ${node.id} 没有可用选项`)
      }
      const ok = await game.choose(optionId)
      if (!ok) {
        throw new Error(`选项不可用：${node.id}:${optionId}`)
      }
      continue
    }

    if (node.type === 'restore') {
      const mode =
        node.stage === 'first'
          ? (options.restore?.first ?? 'aqing')
          : (options.restore?.truth ?? 'correct')
      if (mode === 'skip') {
        const skipped = await game.skipRestore()
        if (!skipped) {
          throw new Error(`无法跳过还原：${node.id}`)
        }
        continue
      }
      const puzzle = getRestorePuzzle(node.puzzle)
      const sequence =
        mode === 'aqing'
          ? [...puzzle.aqing_sequence]
          : [...puzzle.correct_sequence]
      const result = await game.submitRestore(sequence)
      if (!result) {
        throw new Error(`还原提交失败：${node.id}`)
      }
      if (game.nodeId === node.id) {
        throw new Error(`还原未推进：${node.id} outcome=${result.outcome}`)
      }
      continue
    }

    if (node.type === 'composer') {
      const submitted = await game.submitComposer(modules)
      if (!submitted) {
        throw new Error(`消息拼句器提交失败：${node.id}`)
      }
      continue
    }

    if (game.isAdvanceable) {
      const moved = await game.advance()
      if (!moved) {
        throw new Error(`无法推进节点：${node.id}`)
      }
      continue
    }

    throw new Error(`未处理的节点类型：${node.type} @ ${node.id}`)
  }

  throw new Error(`未在 ${maxSteps} 步内到达结局，当前节点：${game.node?.id ?? '无'}`)
}

describe('分支矩阵：真实场景 JSON 从标题走到结局', () => {
  beforeEach(() => {
    clearLocalStorageSave()
    clearGallery()
  })

  it('路径 1：只走 A，行动 A → 结局一，变体一「无知的照旧」', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_01_arrival.choice_1_1': 'accept_directly',
        'scene_03_investigation.hub': ['enter_a', 'finish'],
        ...A_DEEP_CHOICES,
      },
    })

    expect(resolution.ending_id).toBe('ending_01')
    expect(resolution.variant).toBe('unknowing')
    expect(resolution.ending_text_key).toBe('ending_01.unknowing')
    expect(resolution.unlocked_gallery).toBe('照旧倾斜')
    expect(game.variables.final_action).toBe('A')
    expect(game.variables.truth_level).toBe(1)
    expect(game.clueIds).toEqual(expect.arrayContaining(['clue_A1', 'clue_A2']))
    expect(game.clueIds).not.toContain('clue_C2')
    expect(game.clueIds).not.toContain('clue_06')
    expect(game.clueIds).not.toContain('clue_B1')
    expect(game.endingsUnlocked).toContain('ending_01')
  })

  it('路径 2：A+B，行动 B → 结局二 B2 变体（只听见父亲）', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_b', 'finish'],
        ...A_DEEP_CHOICES,
        ...B_GENTLE_CHOICES,
        'scene_06_intervention.final_action': 'action_b',
      },
    })

    expect(resolution.ending_id).toBe('ending_02_b2')
    expect(resolution.variant).toBe('b2')
    expect(resolution.ending_text_key).toBe('ending_02.b2')
    expect(resolution.unlocked_gallery).toBe('收进柜中')
    expect(resolution.archive_notes).toEqual([])
    expect(game.variables.final_action).toBe('B')
    expect(game.variables.truth_level).toBe(1)
    expect(game.clueIds).toEqual(
      expect.arrayContaining(['clue_A1', 'clue_A2', 'clue_B1', 'clue_B6']),
    )
    expect(game.clueIds).not.toContain('clue_C2')
    expect(game.variables.message_modules).toEqual(getDefaultMessageCombo())
  })

  it('路径 3：A+C，行动 B → 结局二 B1 变体（只听见女儿）', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_c', 'finish'],
        ...A_DEEP_CHOICES,
        ...C_GENTLE_CHOICES,
        'scene_06_intervention.final_action': 'action_b',
      },
    })

    expect(resolution.ending_id).toBe('ending_02_b1')
    expect(resolution.variant).toBe('b1')
    expect(resolution.ending_text_key).toBe('ending_02.b1')
    expect(game.variables.final_action).toBe('B')
    expect(game.variables.truth_level).toBe(2)
    expect(game.clueIds).toEqual(
      expect.arrayContaining(['clue_A1', 'clue_A2', 'clue_C2', 'clue_C3', 'clue_06']),
    )
    expect(game.clueIds).not.toContain('clue_B1')
  })

  it('路径 4：A+C+完整还原，行动 C → 结局三《雨停以后》', async () => {
    const game = createGame()
    await game.startNewGame()
    const visited: string[] = []
    const resolution = await driveToEnding(game, {
      visited,
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_c', 'finish'],
        ...A_DEEP_CHOICES,
        ...C_GENTLE_CHOICES,
        'scene_05_recommit.choice_repair_style': 'make_new',
        'scene_06_intervention.final_action': 'action_c',
      },
    })

    expect(resolution.ending_id).toBe('ending_03')
    expect(resolution.variant).toBe('standard')
    expect(resolution.ending_text_key).toBe('ending_03.standard')
    expect(resolution.unlocked_gallery).toBe('两人共持，居中不偏')
    expect(resolution.archive_notes).toEqual([])
    expect(game.variables.final_action).toBe('C')
    expect(game.variables.truth_level).toBe(2)
    expect(game.variables.cognition).toBeGreaterThanOrEqual(2)
    expect(game.variables.repair_style).toBe('全新')
    expect(game.clueIds).toEqual(
      expect.arrayContaining([
        'clue_A1',
        'clue_A2',
        'clue_C2',
        'clue_C3',
        'clue_C4',
        'clue_04',
        'clue_06',
      ]),
    )
    expect(game.clueIds).not.toContain('clue_B1')
    expect(game.endingsUnlocked).toEqual(['ending_03'])
    expect(loadGallery()).toEqual(['ending_03'])
    const familyScene = visited.indexOf('scene_06_intervention.c_epilogue_family_01')
    const daughterFear = visited.indexOf('scene_06_intervention.c_epilogue_line_xiaoman_02')
    const aqingRelease = visited.indexOf('scene_06_intervention.c_epilogue_line_aqing_03')
    const lastSceneBeat = visited.indexOf('scene_06_intervention.c_epilogue_stage_light_off')
    expect(familyScene).toBeGreaterThan(-1)
    expect(daughterFear).toBeGreaterThan(familyScene)
    expect(aqingRelease).toBeGreaterThan(daughterFear)
    expect(lastSceneBeat).toBeGreaterThan(aqingRelease)
    expect(visited.at(-1)).toBe('scene_06_intervention.c_epilogue_stage_light_off')
  })

  it('路径 5：低介入，行动 D → 结局四《未送达》', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_01_arrival.choice_1_1': 'accept_directly',
        'scene_03_investigation.hub': ['finish'],
        'scene_06_intervention.final_action': 'action_d',
      },
    })

    expect(resolution.ending_id).toBe('ending_04')
    expect(resolution.variant).toBe('standard')
    expect(resolution.ending_text_key).toBe('ending_04.standard')
    expect(resolution.unlocked_gallery).toBe('留在橱窗')
    expect(resolution.archive_notes).toEqual([])
    expect(resolution.requires_confirmation).toBe(false)
    expect(game.variables.final_action).toBe('D')
    expect(game.variables.intervene).toBe('低')
    expect(game.variables.truth_level).toBe(1)
    expect(game.clueIds).not.toContain('clue_A1')
    expect(game.clueIds).not.toContain('clue_B1')
    expect(game.clueIds).not.toContain('clue_C1')
    expect(game.clueIds).not.toContain('clue_06')
  })

  it('路径 6：行动 C 但真相不足 → 降级结局二，并记录“真相未完整”', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_c', 'finish'],
        ...A_DEEP_CHOICES,
        ...C_GENTLE_CHOICES,
        'scene_06_intervention.final_action': 'action_c',
      },
      restore: { first: 'aqing', truth: 'skip' },
    })

    expect(game.variables.final_action).toBe('C')
    expect(game.variables.truth_level).toBe(1)
    expect(game.clueIds).not.toContain('clue_06')
    expect(resolution.ending_id).toBe('ending_02_b1')
    expect(resolution.unlocked_gallery).toBe('收进柜中')
    expect(resolution.archive_notes).toEqual(['真相未完整'])
  })

  it('路径 7：行动 C 但小满意愿低 → 挽回失败后降级结局二', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_c', 'finish'],
        ...A_DEEP_CHOICES,
        ...C_LOW_RAPPORT_CHOICES,
        'scene_06_intervention.final_action': 'action_c',
        'scene_06_intervention.c_retry_choice': 'give_up',
      },
    })

    expect(game.variables.truth_level).toBe(2)
    expect(game.variables.rapport_C).toBe('低')
    expect(game.variables.invite_retry_succeeded).toBe(false)
    expect(resolution.ending_id).toBe('ending_02_b1')
    expect(resolution.archive_notes).toEqual(['小满意愿不足，挽回邀请未成功'])
  })

  it('补充：行动 C、小满意愿低但条件齐备，用物证挽回成功 → 结局三', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_b', 'enter_c', 'finish'],
        ...A_DEEP_CHOICES,
        ...B_GENTLE_CHOICES,
        ...C_LOW_RAPPORT_CHOICES,
        'scene_06_intervention.final_action': 'action_c',
        'scene_06_intervention.c_retry_choice': 'retry_with_evidence',
      },
    })

    expect(game.variables.truth_level).toBe(2)
    expect(game.variables.rapport_C).toBe('低')
    expect(game.variables.invite_retry_succeeded).toBe(true)
    expect(game.clueIds).toEqual(expect.arrayContaining(['clue_C3', 'clue_B3']))
    expect(resolution.ending_id).toBe('ending_03')
    expect(resolution.archive_notes).toEqual([])
  })

  it('补充：A 线跳过隐藏片段（缺 clue_A2）→ 还原只到半还原，行动 C 降级结局二', async () => {
    const game = createGame()
    await game.startNewGame()
    const resolution = await driveToEnding(game, {
      choices: {
        'scene_03_investigation.hub': ['enter_a', 'enter_c', 'finish'],
        ...A_DEEP_CHOICES,
        'scene_03_investigation_a.choice_a2_hidden': 'stop_here',
        ...C_GENTLE_CHOICES,
        'scene_06_intervention.final_action': 'action_c',
      },
    })

    expect(game.clueIds).toContain('clue_A1')
    expect(game.clueIds).not.toContain('clue_A2')
    expect(game.variables.truth_level).toBe(1)
    expect(game.clueIds).not.toContain('clue_06')
    expect(resolution.ending_id).toBe('ending_02_b1')
    expect(resolution.archive_notes).toEqual(['真相未完整'])
  })
})
