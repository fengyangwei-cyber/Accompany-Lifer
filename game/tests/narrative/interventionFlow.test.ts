import { describe, expect, it } from 'vitest'
import { getDefaultMessageCombo } from '@/systems/content/messageCatalog'
import { createNarrativeEngine } from '@/systems/narrative/engine'
import { loadScene } from '@/systems/narrative/sceneLoader'
import { createInitialVariables } from '@/systems/narrative/stateMutator'
import type { GameVariables, SaveData } from '@/types/game'

/**
 * R-01 复核回归测试（走查 2026-12-26）：
 * 走查报告「第六场行动选择与消息拼句器出现两轮」。本测试在引擎层面驱动
 * scene_06 全部五条路径，断言任何节点都不会被访问两次（数据与引擎无回跳），
 * 并模拟走查中的快速连按（interactive 节点上重复 advance / 重复提交），
 * 证明重复操作不会导致节点重复呈现——若实机再现「两轮」，根因在 UI 操作层
 * 而非叙事数据或引擎推进逻辑。
 */

const SCENE_06 = 'scene_06_intervention'

function makeSave(variables: GameVariables, clues: string[]): SaveData {
  return {
    version: 'v0.1',
    created_at: '2026-12-26T00:00:00.000Z',
    current_scene: SCENE_06,
    current_node: `${SCENE_06}.open_stage_01`,
    variables: { ...variables, message_modules: [...variables.message_modules] },
    clues: [...clues],
    restore_state: { placed_cards: {}, played_audios: [] },
    endings_unlocked: [],
    choices_made: [],
    visited_scenes: [],
  }
}

function countOccurrences(visited: string[], nodeId: string): number {
  return visited.filter((id) => id === nodeId).length
}

function expectNoRevisit(visited: string[]) {
  const counts = new Map<string, number>()
  for (const id of visited) {
    counts.set(id, (counts.get(id) ?? 0) + 1)
  }
  const dupes = [...counts.entries()].filter(([, count]) => count > 1)
  expect(
    dupes,
    `节点被重复访问：${dupes.map(([id, count]) => `${id}×${count}`).join(', ')}`,
  ).toEqual([])
}

interface DriveOptions {
  action: 'action_a' | 'action_b' | 'action_c' | 'action_d'
  rapport_C?: '低' | '中' | '高'
  retry?: 'retry_with_evidence' | 'give_up'
  clues?: string[]
  maxSteps?: number
}

async function driveIntervention(options: DriveOptions): Promise<string[]> {
  const engine = createNarrativeEngine({ loadScene })
  const variables: GameVariables = {
    ...createInitialVariables(),
    rapport_C: options.rapport_C ?? '高',
  }
  await engine.restore(makeSave(variables, options.clues ?? []))

  const visited: string[] = []
  const maxSteps = options.maxSteps ?? 200

  for (let step = 0; step < maxSteps; step += 1) {
    const node = engine.getNode()
    if (!node) {
      throw new Error('引擎节点丢失')
    }
    if (node.type === 'ending') {
      visited.push(node.id)
      return visited
    }
    visited.push(node.id)

    if (node.type === 'action') {
      // 模拟快速连按：advance 在 action 节点必须无效
      expect(await engine.advance()).toBe(false)
      const ok = await engine.choose(options.action)
      expect(ok, `行动选择失败：${node.id}:${options.action}`).toBe(true)
      // 选择完成后重复点击同一选项必须无效（node 已离开 action）
      expect(await engine.choose(options.action)).toBe(false)
      continue
    }

    if (node.type === 'choice') {
      expect(await engine.advance()).toBe(false)
      const available = engine.getAvailableOptions()
      const targetId = options.retry ?? available[0]?.id
      expect(targetId, `选择节点无可用选项：${node.id}`).toBeDefined()
      const ok = await engine.choose(targetId!)
      expect(ok, `选择失败：${node.id}:${targetId}`).toBe(true)
      continue
    }

    if (node.type === 'composer') {
      // 模拟快速连按：composer 上 advance 必须无效
      for (let i = 0; i < 3; i += 1) {
        expect(await engine.advance(), `composer 上 advance 应无效：${node.id}`).toBe(false)
      }
      const ok = await engine.completeComposer(getDefaultMessageCombo())
      expect(ok, `拼句器提交失败：${node.id}`).toBe(true)
      // 提交后立刻重复提交必须无效
      expect(await engine.completeComposer(getDefaultMessageCombo())).toBe(false)
      continue
    }

    const moved = await engine.advance()
    expect(moved, `节点无法推进：${node.id}（${node.type}）`).toBe(true)
  }

  throw new Error(`未在 ${maxSteps} 步内到达结局，停留：${engine.getNode()?.id ?? '无'}`)
}

describe('scene_06 推进链无回跳（R-01 复核）', () => {
  it('行动 A：final_action 恰出现一次，无拼句器，直达结局', async () => {
    const visited = await driveIntervention({ action: 'action_a' })
    expectNoRevisit(visited)
    expect(countOccurrences(visited, `${SCENE_06}.final_action`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.composer_b`)).toBe(0)
    expect(countOccurrences(visited, `${SCENE_06}.composer_c`)).toBe(0)
    expect(visited.at(-1)).toBe(`${SCENE_06}.ending`)
  })

  it('行动 B：composer_b 恰出现一次，final_action 恰出现一次', async () => {
    const visited = await driveIntervention({ action: 'action_b' })
    expectNoRevisit(visited)
    expect(countOccurrences(visited, `${SCENE_06}.final_action`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.composer_b`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.composer_c`)).toBe(0)
    expect(visited.at(-1)).toBe(`${SCENE_06}.ending`)
  })

  it('行动 C + 小满意愿高：composer_c 恰出现一次，不进入挽回分支', async () => {
    const visited = await driveIntervention({ action: 'action_c', rapport_C: '高' })
    expectNoRevisit(visited)
    expect(countOccurrences(visited, `${SCENE_06}.final_action`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.composer_c`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.c_retry_choice`)).toBe(0)
    expect(visited.at(-1)).toBe(`${SCENE_06}.ending`)
  })

  it('行动 C + 小满意愿低 + 物证挽回成功：c_retry_choice 与 composer_c 各恰一次', async () => {
    const visited = await driveIntervention({
      action: 'action_c',
      rapport_C: '低',
      retry: 'retry_with_evidence',
      clues: ['clue_C3', 'clue_B3'],
    })
    expectNoRevisit(visited)
    expect(countOccurrences(visited, `${SCENE_06}.final_action`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.composer_c`)).toBe(1)
    expect(countOccurrences(visited, `${SCENE_06}.c_retry_choice`)).toBe(1)
    expect(visited.at(-1)).toBe(`${SCENE_06}.ending`)
  })

  it('行动 C + 小满意愿低 + 放弃挽回：无重复访问', async () => {
    const visited = await driveIntervention({
      action: 'action_c',
      rapport_C: '低',
      retry: 'give_up',
    })
    expectNoRevisit(visited)
    expect(countOccurrences(visited, `${SCENE_06}.final_action`)).toBe(1)
    expect(visited.at(-1)).toBe(`${SCENE_06}.ending`)
  })

  it('行动 D：无拼句器，无重复访问', async () => {
    const visited = await driveIntervention({ action: 'action_d' })
    expectNoRevisit(visited)
    expect(countOccurrences(visited, `${SCENE_06}.composer_b`)).toBe(0)
    expect(countOccurrences(visited, `${SCENE_06}.composer_c`)).toBe(0)
    expect(visited.at(-1)).toBe(`${SCENE_06}.ending`)
  })
})
