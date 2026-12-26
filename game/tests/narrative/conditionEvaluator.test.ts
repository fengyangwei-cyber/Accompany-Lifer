import { describe, expect, it } from 'vitest'
import type { ConditionNode, EvaluationContext } from '@/systems/narrative/conditionEvaluator'
import { evaluateCondition } from '@/systems/narrative/conditionEvaluator'
import { createInitialVariables } from '@/systems/narrative/stateMutator'
import type { GameVariables } from '@/types/game'

interface ContextOverrides {
  clues?: readonly string[]
  visitedScenes?: readonly string[]
  choicesMade?: readonly string[]
  variables?: Partial<GameVariables>
}

function makeContext(overrides: ContextOverrides = {}): EvaluationContext {
  const variables: GameVariables = {
    ...createInitialVariables(),
    ...overrides.variables,
  }
  return {
    clues: overrides.clues ?? [],
    variables,
    visitedScenes: overrides.visitedScenes ?? [],
    choicesMade: overrides.choicesMade ?? [],
  }
}

describe('conditionEvaluator', () => {
  it('has_clue 判断线索是否已获得', () => {
    const condition: ConditionNode = { has_clue: 'clue_01' }
    expect(evaluateCondition(condition, makeContext())).toBe(false)
    expect(evaluateCondition(condition, makeContext({ clues: ['clue_01'] }))).toBe(true)
  })

  it('all_of 需要全部满足，any_of 满足其一即可', () => {
    const all: ConditionNode = {
      all_of: [{ has_clue: 'clue_01' }, { has_clue: 'clue_02' }],
    }
    expect(evaluateCondition(all, makeContext({ clues: ['clue_01'] }))).toBe(false)
    expect(evaluateCondition(all, makeContext({ clues: ['clue_01', 'clue_02'] }))).toBe(true)

    const any: ConditionNode = {
      any_of: [{ has_clue: 'clue_01' }, { has_clue: 'clue_02' }],
    }
    expect(evaluateCondition(any, makeContext({ clues: ['clue_02'] }))).toBe(true)
    expect(evaluateCondition(any, makeContext({ clues: ['clue_03'] }))).toBe(false)
  })

  it('not 取反，支持嵌套组合（第二场检查台条件）', () => {
    const notCollected: ConditionNode = { not: { has_clue: 'clue_01' } }
    expect(evaluateCondition(notCollected, makeContext())).toBe(true)
    expect(evaluateCondition(notCollected, makeContext({ clues: ['clue_01'] }))).toBe(false)

    const allFour: ConditionNode = {
      all_of: [
        { has_clue: 'clue_01' },
        { has_clue: 'clue_02' },
        { has_clue: 'clue_03' },
        { has_clue: 'clue_04' },
      ],
    }
    expect(
      evaluateCondition(allFour, makeContext({ clues: ['clue_01', 'clue_02', 'clue_03'] })),
    ).toBe(false)
    expect(
      evaluateCondition(
        allFour,
        makeContext({ clues: ['clue_01', 'clue_02', 'clue_03', 'clue_04'] }),
      ),
    ).toBe(true)

    const nested: ConditionNode = {
      all_of: [
        { has_clue: 'clue_01' },
        { any_of: [{ not: { has_clue: 'clue_05' } }, { has_clue: 'clue_00' }] },
      ],
    }
    expect(evaluateCondition(nested, makeContext({ clues: ['clue_01'] }))).toBe(true)
  })

  it('variable_gte / variable_lte 比较数值变量', () => {
    const gte: ConditionNode = { variable_gte: ['cognition', 2] }
    const lte: ConditionNode = { variable_lte: ['truth_level', 1] }

    expect(evaluateCondition(gte, makeContext({ variables: { cognition: 1 } }))).toBe(false)
    expect(evaluateCondition(gte, makeContext({ variables: { cognition: 2 } }))).toBe(true)
    expect(evaluateCondition(lte, makeContext({ variables: { truth_level: 1 } }))).toBe(true)
    expect(evaluateCondition(lte, makeContext({ variables: { truth_level: 2 } }))).toBe(false)
  })

  it('对非数值变量使用 variable_gte / variable_lte 时返回 false', () => {
    const gte: ConditionNode = { variable_gte: ['rapport_C', 1] }
    expect(evaluateCondition(gte, makeContext())).toBe(false)
    const missing: ConditionNode = { variable_lte: ['not_exists', 1] }
    expect(evaluateCondition(missing, makeContext())).toBe(false)
  })

  it('variable_eq 判断等级、枚举与布尔变量是否相等', () => {
    const context = makeContext({
      variables: { rapport_C: '低', repair_style: '保留旧痕', invite_retry_succeeded: true },
    })
    expect(evaluateCondition({ variable_eq: ['rapport_C', '低'] }, context)).toBe(true)
    expect(evaluateCondition({ variable_eq: ['rapport_C', '高'] }, context)).toBe(false)
    expect(evaluateCondition({ variable_eq: ['repair_style', '保留旧痕'] }, context)).toBe(true)
    expect(evaluateCondition({ variable_eq: ['invite_retry_succeeded', true] }, context)).toBe(true)
    expect(evaluateCondition({ variable_eq: ['missing', null] }, context)).toBe(false)
  })

  it('scene_visited 与 choice_made 读取访问记录', () => {
    const context = makeContext({
      visitedScenes: ['scene_01_arrival', 'scene_02_inspection'],
      choicesMade: ['scene_01_arrival.choice_1_1:ask_more'],
    })
    expect(evaluateCondition({ scene_visited: 'scene_02_inspection' }, context)).toBe(true)
    expect(evaluateCondition({ scene_visited: 'scene_03_investigation_a' }, context)).toBe(false)
    expect(
      evaluateCondition({ choice_made: 'scene_01_arrival.choice_1_1:ask_more' }, context),
    ).toBe(true)
    expect(
      evaluateCondition({ choice_made: 'scene_01_arrival.choice_1_1:accept_directly' }, context),
    ).toBe(false)
  })

  it('空 all_of 为真，空 any_of 为假', () => {
    expect(evaluateCondition({ all_of: [] }, makeContext())).toBe(true)
    expect(evaluateCondition({ any_of: [] }, makeContext())).toBe(false)
  })

  it('未知条件抛出错误', () => {
    expect(() =>
      evaluateCondition({ unknown_operator: true } as unknown as ConditionNode, makeContext()),
    ).toThrow(/无法识别/)
  })
})
