import type { FinalAction, RepairStyle, TrustLevel, TruthLevel } from '@/types/game'

export type MessageTone = 'warm' | 'polite_distant' | 'avoid_trouble'

export interface EndingInput {
  final_action: FinalAction | null
  truth_level: TruthLevel
  rapport_C: TrustLevel
  rapport_B: TrustLevel
  intervene: TrustLevel
  message_modules: readonly string[]
  repair_style: RepairStyle
  clues?: readonly string[]
  message_tone?: MessageTone
  invite_retry_succeeded?: boolean
}

export type EndingId =
  | 'ending_01'
  | 'ending_02_b1'
  | 'ending_02_b2'
  | 'ending_03'
  | 'ending_04'

export type EndingVariant = 'unknowing' | 'informed' | 'b1' | 'b2' | 'standard'

export interface EndingResolution {
  ending_id: EndingId
  variant: EndingVariant
  unlocked_gallery: string
  ending_text_key: string
  archive_notes: string[]
  requires_confirmation: boolean
}

export const B_LINE_CLUES = [
  'clue_B1',
  'clue_B2',
  'clue_B3',
  'clue_B4',
  'clue_B5',
  'clue_B6',
] as const

export const C_LINE_CLUES = ['clue_C1', 'clue_C2', 'clue_C3', 'clue_C4'] as const

const GALLERY = {
  ending_01: '照旧倾斜',
  ending_02: '收进柜中',
  ending_03: '两人共持，居中不偏',
  ending_04: '留在橱窗',
} as const

function hasAnyClue(clues: readonly string[], group: readonly string[]): boolean {
  return clues.some((clue) => group.includes(clue))
}

function resolveEndingTwo(
  input: EndingInput,
  archiveNotes: string[],
): EndingResolution {
  const clues = input.clues ?? []
  const hasB = hasAnyClue(clues, B_LINE_CLUES)
  const hasC = hasAnyClue(clues, C_LINE_CLUES)
  const hasDistantTone =
    input.message_tone === 'polite_distant' || input.message_tone === 'avoid_trouble'

  // B2：客气生疏 / 别添麻烦逻辑；缺 C 线（仅 B 线或三线全缺）；双线齐备但父亲心结未解
  const isB2 = hasDistantTone || !hasC || (hasB && input.rapport_B === '低')
  const variant = isB2 ? 'b2' : 'b1'

  return {
    ending_id: isB2 ? 'ending_02_b2' : 'ending_02_b1',
    variant,
    unlocked_gallery: GALLERY.ending_02,
    ending_text_key: `ending_02.${variant}`,
    archive_notes: archiveNotes,
    requires_confirmation: false,
  }
}

function endingThree(): EndingResolution {
  return {
    ending_id: 'ending_03',
    variant: 'standard',
    unlocked_gallery: GALLERY.ending_03,
    ending_text_key: 'ending_03.standard',
    archive_notes: [],
    requires_confirmation: false,
  }
}

function endingFour(intervene: TrustLevel): EndingResolution {
  return {
    ending_id: 'ending_04',
    variant: 'standard',
    unlocked_gallery: GALLERY.ending_04,
    ending_text_key: 'ending_04.standard',
    archive_notes: [],
    requires_confirmation: intervene !== '低',
  }
}

function endingOne(truthLevel: TruthLevel): EndingResolution {
  const informed = truthLevel === 2
  return {
    ending_id: 'ending_01',
    variant: informed ? 'informed' : 'unknowing',
    unlocked_gallery: GALLERY.ending_01,
    ending_text_key: informed ? 'ending_01.informed' : 'ending_01.unknowing',
    archive_notes: [],
    requires_confirmation: false,
  }
}

/**
 * 按剧本 v1 附录一的优先级判定结局，命中即止：
 * 1. 行动 D（低介入稳定进入结局四；中/高介入需二次确认，仍尊重最终选择）
 * 2. 行动 C 且真相完整、小满意愿 ≥ 中（或低意愿经一次挽回成功）→ 结局三；否则降级结局二
 * 3. 行动 B → 结局二（B1/B2 变体）
 * 4. 行动 A 或未明确选择 → 结局一（按真相完整度区分变体）
 * repair_style 不参与判定。
 */
export function resolveEnding(input: EndingInput): EndingResolution {
  if (input.final_action === 'D') {
    return endingFour(input.intervene)
  }

  if (input.final_action === 'C') {
    const truthComplete = input.truth_level === 2
    const willing = input.rapport_C !== '低'
    const retrySucceeded = input.invite_retry_succeeded === true

    if (truthComplete && (willing || retrySucceeded)) {
      return endingThree()
    }

    const archiveNotes: string[] = []
    if (!truthComplete) {
      archiveNotes.push('真相未完整')
    }
    if (!willing && !retrySucceeded) {
      archiveNotes.push('小满意愿不足，挽回邀请未成功')
    }
    return resolveEndingTwo(input, archiveNotes)
  }

  if (input.final_action === 'B') {
    return resolveEndingTwo(input, [])
  }

  return endingOne(input.truth_level)
}
