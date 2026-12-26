import { describe, expect, it } from 'vitest'
import { applyEffects, createInitialVariables } from '@/systems/narrative/stateMutator'

describe('stateMutator', () => {
  it('createInitialVariables 读取 defaults.yaml 的默认值', () => {
    expect(createInitialVariables()).toEqual({
      truth_level: 0,
      rapport_C: '中',
      rapport_B: '中',
      intervene: '中',
      cognition: 0,
      repair_style: '保留旧痕',
      attitude: null,
      final_action: null,
      message_modules: [],
      invite_retry_succeeded: false,
    })
  })

  it('等级变量按增量升降并钳制在低/中/高之间', () => {
    const base = createInitialVariables()

    const raised = applyEffects(base, { rapport_C: '+2' }).variables
    expect(raised.rapport_C).toBe('高')

    expect(applyEffects(raised, { rapport_C: '+1' }).variables.rapport_C).toBe('高')
    expect(applyEffects(base, { rapport_C: '-1' }).variables.rapport_C).toBe('低')
    expect(applyEffects(base, { rapport_C: '-5' }).variables.rapport_C).toBe('低')
    expect(applyEffects(base, { intervene: '-1' }).variables.intervene).toBe('低')
    expect(applyEffects(base, { intervene: '+1' }).variables.intervene).toBe('高')
    expect(applyEffects(base, { rapport_B: '+0' }).variables.rapport_B).toBe('中')
  })

  it('等级变量支持直接设置绝对值', () => {
    const base = createInitialVariables()
    const result = applyEffects(base, { rapport_B: '高', intervene: '低', rapport_C: '中' })
    expect(result.variables.rapport_B).toBe('高')
    expect(result.variables.intervene).toBe('低')
    expect(result.variables.rapport_C).toBe('中')
  })

  it('cognition 与 truth_level 按增量累加并钳制上下界', () => {
    const base = createInitialVariables()

    expect(applyEffects(base, { cognition: '+1' }).variables.cognition).toBe(1)
    expect(applyEffects(base, { cognition: '+9' }).variables.cognition).toBe(3)
    expect(applyEffects(base, { cognition: '-3' }).variables.cognition).toBe(0)
    expect(applyEffects(base, { truth_level: '+1' }).variables.truth_level).toBe(1)
    expect(applyEffects(base, { truth_level: '+5' }).variables.truth_level).toBe(2)
    expect(applyEffects(base, { truth_level: '-1' }).variables.truth_level).toBe(0)
    expect(applyEffects(base, { truth_level: 2 }).variables.truth_level).toBe(2)
  })

  it('支持设置 attitude、repair_style、final_action、message_modules 与 invite_retry_succeeded', () => {
    const base = createInitialVariables()
    const result = applyEffects(base, {
      attitude: '质疑',
      repair_style: '全新',
      final_action: 'C',
      message_modules: ['cancel_pickup', 'soup', 'phone_call'],
      invite_retry_succeeded: true,
    })

    expect(result.variables.attitude).toBe('质疑')
    expect(result.variables.repair_style).toBe('全新')
    expect(result.variables.final_action).toBe('C')
    expect(result.variables.message_modules).toEqual(['cancel_pickup', 'soup', 'phone_call'])
    expect(result.variables.invite_retry_succeeded).toBe(true)

    const cleared = applyEffects(result.variables, {
      final_action: null,
      attitude: null,
      message_modules: [],
      invite_retry_succeeded: false,
    })
    expect(cleared.variables.final_action).toBeNull()
    expect(cleared.variables.attitude).toBeNull()
    expect(cleared.variables.message_modules).toEqual([])
    expect(cleared.variables.invite_retry_succeeded).toBe(false)
  })

  it('add_clues 返回去重后的新增线索列表，且不修改原变量', () => {
    const base = createInitialVariables()
    const before = structuredClone(base)

    const result = applyEffects(base, {
      add_clues: ['clue_01', 'clue_01', 'clue_02'],
    })

    expect(result.addedClues).toEqual(['clue_01', 'clue_02'])
    expect(base).toEqual(before)
  })

  it('不修改传入的变量对象与数组（不可变更新）', () => {
    const base = createInitialVariables()
    const snapshot = structuredClone(base)

    const result = applyEffects(base, {
      rapport_C: '+1',
      cognition: '+1',
      message_modules: ['soup'],
      attitude: '中立',
    })

    expect(base).toEqual(snapshot)
    expect(result.variables).not.toBe(base)
    expect(result.variables.message_modules).not.toBe(base.message_modules)
  })

  it('无效的字段、效果值或数组参数会抛错', () => {
    const base = createInitialVariables()

    expect(() =>
      applyEffects(base, { unknown_field: 'x' } as unknown as Parameters<typeof applyEffects>[1]),
    ).toThrow(/未知的状态效果字段/)
    expect(() => applyEffects(base, { rapport_C: 'abc' })).toThrow(/无效的 rapport_C/)
    expect(() => applyEffects(base, { cognition: 1.5 })).toThrow(/整数/)
    expect(() => applyEffects(base, { repair_style: '其他' as '全新' })).toThrow(
      /无效的 repair_style/,
    )
    expect(() => applyEffects(base, { attitude: '犹豫' as '中立' })).toThrow(
      /无效的 attitude/,
    )
    expect(() => applyEffects(base, { final_action: 'E' as 'A' })).toThrow(
      /无效的 final_action/,
    )
    expect(() =>
      applyEffects(base, { message_modules: 'soup' as unknown as string[] }),
    ).toThrow(/字符串数组/)
    expect(() =>
      applyEffects(base, { invite_retry_succeeded: 'yes' as unknown as boolean }),
    ).toThrow(/布尔值/)
  })
})
