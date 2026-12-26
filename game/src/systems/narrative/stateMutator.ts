import { load } from 'js-yaml'
import defaultsRaw from '../../../content/data/defaults.yaml?raw'
import type {
  Attitude,
  CognitionLevel,
  FinalAction,
  GameVariables,
  RepairStyle,
  TrustLevel,
  TruthLevel,
} from '@/types/game'

const LEVELS: readonly TrustLevel[] = ['低', '中', '高']
const MAX_COGNITION = 3
const MAX_TRUTH_LEVEL = 2

const DEFAULT_VARIABLES = (load(defaultsRaw) as { initial_variables: GameVariables })
  .initial_variables

export function createInitialVariables(): GameVariables {
  return {
    ...DEFAULT_VARIABLES,
    message_modules: [...DEFAULT_VARIABLES.message_modules],
  }
}

export interface StateEffect {
  rapport_C?: TrustLevel | number | string
  rapport_B?: TrustLevel | number | string
  intervene?: TrustLevel | number | string
  cognition?: CognitionLevel | number | string
  truth_level?: TruthLevel | number | string
  repair_style?: RepairStyle
  attitude?: Attitude | null
  final_action?: FinalAction | null
  message_modules?: string[]
  invite_retry_succeeded?: boolean
  add_clues?: string[]
}

export interface MutationResult {
  variables: GameVariables
  addedClues: string[]
}

function parseDelta(value: string): number | null {
  if (!/^[+-]\d+$/.test(value.trim())) {
    return null
  }
  return Number(value)
}

function isTrustLevel(value: unknown): value is TrustLevel {
  return value === '低' || value === '中' || value === '高'
}

function applyTrustLevel(current: TrustLevel, effect: unknown, field: string): TrustLevel {
  if (isTrustLevel(effect)) {
    return effect
  }
  const delta = typeof effect === 'string' ? parseDelta(effect) : null
  if (delta === null) {
    throw new Error(`无效的 ${field} 效果值：${String(effect)}`)
  }
  const nextIndex = LEVELS.indexOf(current) + delta
  const clampedIndex = Math.min(LEVELS.length - 1, Math.max(0, nextIndex))
  return LEVELS[clampedIndex]!
}

function applyBoundedNumber(
  current: number,
  effect: unknown,
  min: number,
  max: number,
  field: string,
): number {
  let next: number
  if (typeof effect === 'number') {
    next = effect
  } else if (typeof effect === 'string' && parseDelta(effect) !== null) {
    next = current + Number(effect)
  } else {
    throw new Error(`无效的 ${field} 效果值：${String(effect)}`)
  }
  if (!Number.isInteger(next)) {
    throw new Error(`${field} 必须是整数：${next}`)
  }
  return Math.min(max, Math.max(min, next))
}

export function applyEffects(
  variables: GameVariables,
  effects: StateEffect = {},
): MutationResult {
  const next: GameVariables = { ...variables, message_modules: [...variables.message_modules] }
  const addedClues: string[] = []

  for (const [key, value] of Object.entries(effects)) {
    if (value === undefined) {
      continue
    }

    switch (key) {
      case 'rapport_C':
        next.rapport_C = applyTrustLevel(variables.rapport_C, value, key)
        break
      case 'rapport_B':
        next.rapport_B = applyTrustLevel(variables.rapport_B, value, key)
        break
      case 'intervene':
        next.intervene = applyTrustLevel(variables.intervene, value, key)
        break
      case 'cognition':
        next.cognition = applyBoundedNumber(
          variables.cognition,
          value,
          0,
          MAX_COGNITION,
          key,
        ) as CognitionLevel
        break
      case 'truth_level':
        next.truth_level = applyBoundedNumber(
          variables.truth_level,
          value,
          0,
          MAX_TRUTH_LEVEL,
          key,
        ) as TruthLevel
        break
      case 'repair_style':
        if (value !== '全新' && value !== '保留旧痕') {
          throw new Error(`无效的 repair_style 效果值：${String(value)}`)
        }
        next.repair_style = value
        break
      case 'attitude':
        if (value !== null && value !== '质疑' && value !== '认同' && value !== '中立') {
          throw new Error(`无效的 attitude 效果值：${String(value)}`)
        }
        next.attitude = value
        break
      case 'final_action':
        if (value !== null && value !== 'A' && value !== 'B' && value !== 'C' && value !== 'D') {
          throw new Error(`无效的 final_action 效果值：${String(value)}`)
        }
        next.final_action = value
        break
      case 'message_modules':
        if (!Array.isArray(value) || !value.every((item) => typeof item === 'string')) {
          throw new Error('message_modules 必须是字符串数组')
        }
        next.message_modules = [...value]
        break
      case 'invite_retry_succeeded':
        if (typeof value !== 'boolean') {
          throw new Error('invite_retry_succeeded 必须是布尔值')
        }
        next.invite_retry_succeeded = value
        break
      case 'add_clues':
        if (!Array.isArray(value) || !value.every((item) => typeof item === 'string')) {
          throw new Error('add_clues 必须是字符串数组')
        }
        for (const clueId of value) {
          if (!addedClues.includes(clueId)) {
            addedClues.push(clueId)
          }
        }
        break
      default:
        throw new Error(`未知的状态效果字段：${key}`)
    }
  }

  return { variables: next, addedClues }
}
