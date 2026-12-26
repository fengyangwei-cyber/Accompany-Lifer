import puzzleJson from '@content/data/restore_puzzle.json'
import type { ConditionNode } from '@/systems/narrative/conditionEvaluator'

export interface RestoreLocation {
  id: string
  name: string
  note: string
}

export interface RestoreStandee {
  id: string
  name: string
  note: string
}

export interface RestoreItem {
  id: string
  name: string
  note: string
}

export interface RestoreSoundCard {
  id: string
  name: string
  description: string
  play_after: string | null
  trigger_conditions: ConditionNode | null
}

export interface RestoreAqingRule {
  step: number
  title: string
  description: string
}

export interface RestoreStep {
  step: number
  id: string
  title: string
  description: string
  standee_ids: string[]
  item_ids: string[]
  sound_ids: string[]
  location_id: string
}

export interface RestoreContradiction {
  id: string
  title: string
  required_clues: string[]
  summary: string
}

export interface RestorePuzzleDefinition {
  id: string
  title: string
  time: string
  location: string
  lighting: string
  aqing_rules: RestoreAqingRule[]
  aqing_sequence: string[]
  standees: RestoreStandee[]
  items: RestoreItem[]
  locations: RestoreLocation[]
  sound_cards: RestoreSoundCard[]
  correct_sequence: string[]
  steps: RestoreStep[]
  contradictions: RestoreContradiction[]
  truth_conditions: ConditionNode
}

const puzzle = puzzleJson as unknown as RestorePuzzleDefinition

export const restorePuzzle: RestorePuzzleDefinition = puzzle

export function getRestorePuzzle(puzzleId: string): RestorePuzzleDefinition {
  if (puzzleId !== puzzle.id) {
    throw new Error(`未找到还原板数据：${puzzleId}`)
  }
  return puzzle
}

export function getSoundCardName(puzzleDef: RestorePuzzleDefinition, cardId: string): string {
  return puzzleDef.sound_cards.find((card) => card.id === cardId)?.name ?? cardId
}

export function getRestoreClueNames(puzzleDef: RestorePuzzleDefinition): Record<string, string> {
  return Object.fromEntries(
    puzzleDef.contradictions.flatMap((item) =>
      item.required_clues.map((clueId) => [clueId, item.title] as const),
    ),
  )
}
