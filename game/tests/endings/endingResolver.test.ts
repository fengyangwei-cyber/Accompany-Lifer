import { describe, expect, it } from 'vitest'
import type { EndingInput } from '@/systems/endings/endingResolver'
import { resolveEnding } from '@/systems/endings/endingResolver'

function makeInput(overrides: Partial<EndingInput> = {}): EndingInput {
  return {
    final_action: 'A',
    truth_level: 0,
    rapport_C: '中',
    rapport_B: '中',
    intervene: '中',
    message_modules: ['cancel_pickup', 'soup', 'phone_call'],
    repair_style: '保留旧痕',
    clues: [],
    ...overrides,
  }
}

describe('endingResolver：附录一判定优先级', () => {
  describe('优先级 1：结局四《未送达》', () => {
    it('行动 D 且介入倾向低 → 结局四，即使真相完整、小满意愿高', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'D',
          intervene: '低',
          truth_level: 2,
          rapport_C: '高',
          rapport_B: '高',
          clues: ['clue_C1', 'clue_C2', 'clue_C3', 'clue_B1', 'clue_B6'],
        }),
      )

      expect(result.ending_id).toBe('ending_04')
      expect(result.variant).toBe('standard')
      expect(result.ending_text_key).toBe('ending_04.standard')
      expect(result.unlocked_gallery).toBe('留在橱窗')
      expect(result.archive_notes).toEqual([])
      expect(result.requires_confirmation).toBe(false)
    })

    it('行动 D 且介入倾向中/高 → 仍进入结局四，但需要二次确认', () => {
      const medium = resolveEnding(
        makeInput({ final_action: 'D', intervene: '中', truth_level: 2 }),
      )
      expect(medium.ending_id).toBe('ending_04')
      expect(medium.requires_confirmation).toBe(true)

      const high = resolveEnding(
        makeInput({ final_action: 'D', intervene: '高', truth_level: 2 }),
      )
      expect(high.ending_id).toBe('ending_04')
      expect(high.requires_confirmation).toBe(true)
    })
  })

  describe('优先级 2：结局三《雨停以后》与降级', () => {
    it('行动 C、真相完整、小满意愿中 → 结局三', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'C',
          truth_level: 2,
          rapport_C: '中',
          clues: ['clue_C2', 'clue_C3', 'clue_B3'],
        }),
      )

      expect(result.ending_id).toBe('ending_03')
      expect(result.variant).toBe('standard')
      expect(result.ending_text_key).toBe('ending_03.standard')
      expect(result.unlocked_gallery).toBe('两人共持，居中不偏')
      expect(result.archive_notes).toEqual([])
    })

    it('行动 C、真相完整、小满意愿高 → 结局三', () => {
      const result = resolveEnding(
        makeInput({ final_action: 'C', truth_level: 2, rapport_C: '高' }),
      )
      expect(result.ending_id).toBe('ending_03')
    })

    it('行动 C 但缺 truth_level → 降级结局二，并在档案注明“真相未完整”', () => {
      for (const truthLevel of [0, 1] as const) {
        const result = resolveEnding(
          makeInput({
            final_action: 'C',
            truth_level: truthLevel,
            rapport_C: '高',
            clues: ['clue_C2', 'clue_C3'],
          }),
        )

        expect(result.ending_id).toBe('ending_02_b1')
        expect(result.archive_notes).toContain('真相未完整')
      }
    })

    it('行动 C、真相完整但小满意愿低：挽回失败则降级结局二', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'C',
          truth_level: 2,
          rapport_C: '低',
          clues: ['clue_C2', 'clue_C3'],
        }),
      )

      expect(result.ending_id).toBe('ending_02_b1')
      expect(result.archive_notes).toEqual(['小满意愿不足，挽回邀请未成功'])
    })

    it('行动 C、真相完整、小满意愿低但挽回成功一次 → 结局三', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'C',
          truth_level: 2,
          rapport_C: '低',
          invite_retry_succeeded: true,
          clues: ['clue_C2', 'clue_C3'],
        }),
      )

      expect(result.ending_id).toBe('ending_03')
      expect(result.archive_notes).toEqual([])
    })

    it('行动 C 同时缺真相与小满意愿时，两项档案说明都记录', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'C',
          truth_level: 1,
          rapport_C: '低',
          clues: ['clue_C2'],
        }),
      )

      expect(result.ending_id).toBe('ending_02_b1')
      expect(result.archive_notes).toEqual(['真相未完整', '小满意愿不足，挽回邀请未成功'])
    })
  })

  describe('优先级 3：结局二《这次没去》B1 / B2 变体', () => {
    it('B1：仅/主要掌握 C 线、缺 B 线', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'B',
          truth_level: 2,
          clues: ['clue_C1', 'clue_C2', 'clue_C3'],
        }),
      )

      expect(result.ending_id).toBe('ending_02_b1')
      expect(result.variant).toBe('b1')
      expect(result.ending_text_key).toBe('ending_02.b1')
      expect(result.unlocked_gallery).toBe('收进柜中')
    })

    it('B2：仅/主要掌握 B 线、缺 C 线', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'B',
          truth_level: 2,
          clues: ['clue_B1', 'clue_B3', 'clue_B6'],
        }),
      )

      expect(result.ending_id).toBe('ending_02_b2')
      expect(result.variant).toBe('b2')
      expect(result.ending_text_key).toBe('ending_02.b2')
      expect(result.unlocked_gallery).toBe('收进柜中')
    })

    it('B2：三线全缺时默认误解最深', () => {
      const none = resolveEnding(makeInput({ final_action: 'B', clues: [] }))
      expect(none.ending_id).toBe('ending_02_b2')

      const onlyA = resolveEnding(makeInput({ final_action: 'B', clues: ['clue_A1', 'clue_A2'] }))
      expect(onlyA.ending_id).toBe('ending_02_b2')
    })

    it('B、C 两线都有时由父亲心结（rapport_B）决定变体', () => {
      const clues = ['clue_B1', 'clue_B6', 'clue_C2', 'clue_C3']
      expect(
        resolveEnding(makeInput({ final_action: 'B', clues, rapport_B: '低' })).ending_id,
      ).toBe('ending_02_b2')
      expect(
        resolveEnding(makeInput({ final_action: 'B', clues, rapport_B: '中' })).ending_id,
      ).toBe('ending_02_b1')
      expect(
        resolveEnding(makeInput({ final_action: 'B', clues, rapport_B: '高' })).ending_id,
      ).toBe('ending_02_b1')
    })

    it('使用客气生疏消息或“别添麻烦”逻辑时强制进入 B2', () => {
      const cClues = ['clue_C1', 'clue_C2', 'clue_C3', 'clue_C4']

      expect(
        resolveEnding(
          makeInput({ final_action: 'B', clues: cClues, message_tone: 'polite_distant' }),
        ).ending_id,
      ).toBe('ending_02_b2')

      expect(
        resolveEnding(
          makeInput({ final_action: 'B', clues: cClues, message_tone: 'avoid_trouble' }),
        ).ending_id,
      ).toBe('ending_02_b2')
    })
  })

  describe('优先级 4：结局一《雨里照旧》与默认兜底', () => {
    it('行动 A 且真相不完整 → 变体一“无知的照旧”', () => {
      for (const truthLevel of [0, 1] as const) {
        const result = resolveEnding(
          makeInput({ final_action: 'A', truth_level: truthLevel }),
        )
        expect(result.ending_id).toBe('ending_01')
        expect(result.variant).toBe('unknowing')
        expect(result.ending_text_key).toBe('ending_01.unknowing')
        expect(result.unlocked_gallery).toBe('照旧倾斜')
      }
    })

    it('行动 A 且真相完整 → 变体二“知情后的尊重”', () => {
      const result = resolveEnding(makeInput({ final_action: 'A', truth_level: 2 }))

      expect(result.ending_id).toBe('ending_01')
      expect(result.variant).toBe('informed')
      expect(result.ending_text_key).toBe('ending_01.informed')
    })

    it('未作明确选择（final_action 为空）按初始委托兜底进入结局一', () => {
      expect(resolveEnding(makeInput({ final_action: null, truth_level: 1 })).variant).toBe(
        'unknowing',
      )
      expect(resolveEnding(makeInput({ final_action: null, truth_level: 2 })).variant).toBe(
        'informed',
      )
    })

    it('行动 A 即使真相完整、小满意愿高也不会误入结局三', () => {
      const result = resolveEnding(
        makeInput({
          final_action: 'A',
          truth_level: 2,
          rapport_C: '高',
          clues: ['clue_C1', 'clue_C2', 'clue_C3', 'clue_C4', 'clue_A1', 'clue_A2'],
        }),
      )

      expect(result.ending_id).toBe('ending_01')
    })
  })

  describe('审美选择不惩罚', () => {
    it('repair_style 全新 / 保留旧痕 不影响任何结局判定', () => {
      const cases: EndingInput[] = [
        makeInput({ final_action: 'A', truth_level: 2 }),
        makeInput({ final_action: 'B', clues: ['clue_C2'] }),
        makeInput({ final_action: 'C', truth_level: 2, rapport_C: '高' }),
        makeInput({ final_action: 'D', intervene: '低' }),
      ]

      for (const base of cases) {
        const fresh = resolveEnding({ ...base, repair_style: '全新' })
        const kept = resolveEnding({ ...base, repair_style: '保留旧痕' })
        expect(fresh).toEqual(kept)
      }
    })
  })
})
