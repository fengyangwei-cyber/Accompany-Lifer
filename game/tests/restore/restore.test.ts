import { describe, expect, it } from 'vitest'
import { restorePuzzle } from '@/systems/content/restoreCatalog'
import type { EvaluationContext } from '@/systems/narrative/conditionEvaluator'
import { createInitialVariables } from '@/systems/narrative/stateMutator'
import { buildAudioSequence } from '@/systems/restore/audioSequencer'
import {
  evaluateRestoreSequence,
  markAudioPlayed,
  placeCard,
  validateRestore,
} from '@/systems/restore/restorePuzzle'

describe('restorePuzzle', () => {
  const solution = {
    slot_arrive: 'card_father',
    slot_fall: 'card_umbrella_broken',
    slot_return: 'card_steps_back',
  }

  it('完整且正确时通过', () => {
    const state = { placed_cards: { ...solution } }
    expect(validateRestore(state, solution)).toEqual({
      valid: true,
      missingSlots: [],
      mismatchedSlots: [],
    })
  })

  it('报告缺失与错位卡槽', () => {
    const state = { placed_cards: { slot_arrive: 'card_father', slot_fall: 'card_wrong' } }
    expect(validateRestore(state, solution)).toEqual({
      valid: false,
      missingSlots: ['slot_return'],
      mismatchedSlots: ['slot_fall'],
    })
  })

  it('placeCard 与 markAudioPlayed 返回新状态且不修改原状态', () => {
    const state = { placed_cards: {}, played_audios: [] as string[] }

    const placed = placeCard(state, 'slot_arrive', 'card_father')
    expect(placed.placed_cards).toEqual({ slot_arrive: 'card_father' })
    expect(state.placed_cards).toEqual({})

    const played = markAudioPlayed(placed, 'audio_steps_back')
    expect(played.played_audios).toEqual(['audio_steps_back'])
    expect(markAudioPlayed(played, 'audio_steps_back')).toBe(played)
  })
})

describe('audioSequencer', () => {
  it('按 play_after 依赖排序，并保持无依赖卡的相对顺序', () => {
    const steps = [
      { audio_id: 'return_steps', play_after: 'cashier_bell' },
      { audio_id: 'rain' },
      { audio_id: 'cashier_bell', play_after: 'luggage' },
      { audio_id: 'luggage' },
    ]

    expect(buildAudioSequence(steps).map((step) => step.audio_id)).toEqual([
      'luggage',
      'cashier_bell',
      'return_steps',
      'rain',
    ])
  })

  it('循环依赖、重复卡与不存在的依赖都会抛错', () => {
    expect(() =>
      buildAudioSequence([
        { audio_id: 'fall', play_after: 'steps' },
        { audio_id: 'steps', play_after: 'fall' },
      ]),
    ).toThrow(/循环依赖/)

    expect(() =>
      buildAudioSequence([
        { audio_id: 'rain' },
        { audio_id: 'rain' },
      ]),
    ).toThrow(/重复的音频卡/)

    expect(() =>
      buildAudioSequence([{ audio_id: 'fall', play_after: 'not_exists' }]),
    ).toThrow(/不存在的卡/)
  })
})

const FULL_CLUES = ['clue_A1', 'clue_A2', 'clue_C2', 'clue_C3', 'clue_04']

function makeRestoreContext(clues: string[]): EvaluationContext {
  return {
    clues,
    variables: createInitialVariables(),
    visitedScenes: [],
    choicesMade: [],
  }
}

const restoreRules = {
  correctSequence: restorePuzzle.correct_sequence,
  soundCards: restorePuzzle.sound_cards,
  truthConditions: restorePuzzle.truth_conditions,
}

describe('南站还原板数据与判定', () => {
  it('包含 4 个人物立牌、6 张物品卡、8 张声音卡、5 个位置区与九步正确顺序', () => {
    expect(restorePuzzle.standees).toHaveLength(4)
    expect(restorePuzzle.standees.map((item) => item.name)).toEqual([
      '林国平',
      '林小满',
      '站务员',
      '旅客',
    ])
    expect(restorePuzzle.items).toHaveLength(6)
    expect(restorePuzzle.items.map((item) => item.name)).toEqual([
      '旧伞（断骨状态）',
      '行李箱',
      '毛巾',
      '毛巾包装纸',
      '热水',
      '地坪碎屑',
    ])
    expect(restorePuzzle.sound_cards).toHaveLength(8)
    expect(restorePuzzle.sound_cards.map((card) => card.name)).toEqual([
      '雨声',
      '南站广播',
      '倒地声',
      '骨折声',
      '行李箱远去',
      '折返脚步',
      '便利店门铃',
      '站务员哨声',
    ])
    expect(restorePuzzle.locations.map((item) => item.name)).toEqual([
      '3 号出口',
      '避雨处',
      '便利店',
      '岗亭',
      '站台通道',
    ])
    expect(restorePuzzle.steps.map((step) => step.title)).toEqual([
      '林国平提前等待',
      '滑倒、伞骨折断',
      '小满冲上前',
      '争吵片段',
      '小满短暂离开去求助',
      '折返脚步',
      '便利店购买毛巾热水',
      '站务员协助',
      '最终共同离开',
    ])
  })

  it('九步声音卡顺序与 correct_sequence 一致，每张声音卡带 play_after 与 trigger_conditions 字段', () => {
    const flattened = restorePuzzle.steps.flatMap((step) => step.sound_ids)
    expect(flattened).toEqual(restorePuzzle.correct_sequence)
    for (const [index, card] of restorePuzzle.sound_cards.entries()) {
      expect(card).toHaveProperty('play_after')
      expect(card).toHaveProperty('trigger_conditions')
      if (index === 0) {
        expect(card.play_after).toBeNull()
      } else {
        expect(card.play_after).toBe(restorePuzzle.correct_sequence[index - 1])
      }
    }
    expect(restorePuzzle.aqing_sequence).toHaveLength(5)
  })

  it('按阿倾版本摆放 → wrong（不判负）；线索齐备且正确顺序 → full（truth_level=2）', () => {
    const aqingResult = evaluateRestoreSequence(
      restorePuzzle.aqing_sequence,
      restoreRules,
      makeRestoreContext(FULL_CLUES),
    )
    expect(aqingResult.outcome).toBe('wrong')
    expect(aqingResult.orderCorrect).toBe(false)
    expect(aqingResult.missingCards).toEqual([
      'sound_return_steps',
      'sound_konbini_bell',
      'sound_whistle',
    ])

    const full = evaluateRestoreSequence(
      restorePuzzle.correct_sequence,
      restoreRules,
      makeRestoreContext(FULL_CLUES),
    )
    expect(full.outcome).toBe('full')
    expect(full.orderCorrect).toBe(true)
    expect(full.unmetTriggers).toEqual([])
    expect(full.truthConditionsMet).toBe(true)
  })

  it('顺序正确但缺折返证词/物证 → partial（只能停在半还原）', () => {
    const result = evaluateRestoreSequence(
      restorePuzzle.correct_sequence,
      restoreRules,
      makeRestoreContext(['clue_A1', 'clue_A2', 'clue_04']),
    )
    expect(result.outcome).toBe('partial')
    expect(result.orderCorrect).toBe(true)
    expect(result.unmetTriggers).toEqual([
      'sound_return_steps',
      'sound_konbini_bell',
      'sound_whistle',
    ])
    expect(result.truthConditionsMet).toBe(false)
  })

  it('顺序正确、声音卡触发条件满足但缺隐藏记忆 clue_A2 → partial', () => {
    const result = evaluateRestoreSequence(
      restorePuzzle.correct_sequence,
      restoreRules,
      makeRestoreContext(['clue_A1', 'clue_C2', 'clue_C3', 'clue_04']),
    )
    expect(result.outcome).toBe('partial')
    expect(result.unmetTriggers).toEqual([])
    expect(result.truthConditionsMet).toBe(false)
  })

  it('顺序错位、缺卡与重复卡会被准确指出', () => {
    const sequence = [
      'sound_rain',
      'sound_fall',
      'sound_broadcast',
      'sound_bone_break',
      'sound_luggage_away',
      'sound_return_steps',
      'sound_konbini_bell',
      'sound_konbini_bell',
    ]
    const result = evaluateRestoreSequence(
      sequence,
      restoreRules,
      makeRestoreContext(FULL_CLUES),
    )
    expect(result.outcome).toBe('wrong')
    expect(result.wrongPositions).toEqual(expect.arrayContaining([2, 3, 8]))
    expect(result.missingCards).toEqual(['sound_whistle'])
    expect(result.duplicateCards).toEqual(['sound_konbini_bell'])
  })
})
