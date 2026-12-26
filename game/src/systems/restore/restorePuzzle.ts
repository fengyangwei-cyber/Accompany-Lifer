import type { ConditionNode, EvaluationContext } from '@/systems/narrative/conditionEvaluator'
import { evaluateCondition } from '@/systems/narrative/conditionEvaluator'
import type { RestoreState } from '@/types/game'

export type RestoreSolution = Readonly<Record<string, string | null>>

export interface RestoreValidation {
  valid: boolean
  missingSlots: string[]
  mismatchedSlots: string[]
}

export function validateRestore(
  state: Pick<RestoreState, 'placed_cards'>,
  solution: RestoreSolution,
): RestoreValidation {
  const missingSlots: string[] = []
  const mismatchedSlots: string[] = []

  for (const [slotId, expectedCardId] of Object.entries(solution)) {
    if (expectedCardId === null) {
      continue
    }
    const placedCardId = state.placed_cards[slotId] ?? null
    if (placedCardId === null) {
      missingSlots.push(slotId)
    } else if (placedCardId !== expectedCardId) {
      mismatchedSlots.push(slotId)
    }
  }

  return {
    valid: missingSlots.length === 0 && mismatchedSlots.length === 0,
    missingSlots,
    mismatchedSlots,
  }
}

export function placeCard(
  state: RestoreState,
  slotId: string,
  cardId: string | null,
): RestoreState {
  return {
    ...state,
    placed_cards: { ...state.placed_cards, [slotId]: cardId },
  }
}

export function markAudioPlayed(state: RestoreState, audioId: string): RestoreState {
  if (state.played_audios.includes(audioId)) {
    return state
  }
  return {
    ...state,
    played_audios: [...state.played_audios, audioId],
  }
}

export interface SoundCardRule {
  id: string
  name?: string
  play_after?: string | null
  trigger_conditions?: ConditionNode | null
}

export interface RestoreRules {
  correctSequence: readonly string[]
  soundCards: readonly SoundCardRule[]
  truthConditions?: ConditionNode | null
}

export type RestoreOutcome = 'full' | 'partial' | 'wrong'

export interface RestoreEvaluation {
  outcome: RestoreOutcome
  orderCorrect: boolean
  wrongPositions: number[]
  missingCards: string[]
  extraCards: string[]
  duplicateCards: string[]
  unmetTriggers: string[]
  truthConditionsMet: boolean
}

/**
 * 判定声音卡播放顺序：
 * - 顺序与正确顺序完全一致，且所有声音卡 trigger_conditions、真相条件均满足 → full；
 * - 顺序正确但线索/触发条件不足 → partial（半还原，truth_level 停留在 1）；
 * - 顺序不对 → wrong（不判负，可重摆）。
 */
export function evaluateRestoreSequence(
  sequence: readonly string[],
  rules: RestoreRules,
  context: EvaluationContext,
): RestoreEvaluation {
  const correct = rules.correctSequence
  const missingCards = correct.filter((cardId) => !sequence.includes(cardId))
  const extraCards = sequence.filter((cardId) => !correct.includes(cardId))
  const duplicateCards = [
    ...new Set(sequence.filter((cardId, index) => sequence.indexOf(cardId) !== index)),
  ]

  const maxLength = Math.max(correct.length, sequence.length)
  const wrongPositions: number[] = []
  for (let index = 0; index < maxLength; index += 1) {
    if (sequence[index] !== correct[index]) {
      wrongPositions.push(index + 1)
    }
  }
  const orderCorrect = sequence.length === correct.length && wrongPositions.length === 0

  const cardMap = new Map(rules.soundCards.map((card) => [card.id, card]))
  const unmetTriggers: string[] = []
  for (const cardId of correct) {
    const card = cardMap.get(cardId)
    if (!card) {
      continue
    }
    if (card.trigger_conditions && !evaluateCondition(card.trigger_conditions, context)) {
      unmetTriggers.push(cardId)
    }
  }

  const truthConditionsMet =
    !rules.truthConditions || evaluateCondition(rules.truthConditions, context)

  let outcome: RestoreOutcome
  if (!orderCorrect) {
    outcome = 'wrong'
  } else if (unmetTriggers.length > 0 || !truthConditionsMet) {
    outcome = 'partial'
  } else {
    outcome = 'full'
  }

  return {
    outcome,
    orderCorrect,
    wrongPositions,
    missingCards,
    extraCards,
    duplicateCards,
    unmetTriggers,
    truthConditionsMet,
  }
}
