import type { GameVariables } from '@/types/game'

export type ConditionNode =
  | { all_of: ConditionNode[] }
  | { any_of: ConditionNode[] }
  | { not: ConditionNode }
  | { has_clue: string }
  | { variable_gte: [key: string, value: number] }
  | { variable_lte: [key: string, value: number] }
  | { variable_eq: [key: string, value: string | number | boolean | null] }
  | { scene_visited: string }
  | { choice_made: string }

export interface EvaluationContext {
  clues: readonly string[]
  variables: GameVariables
  visitedScenes: readonly string[]
  choicesMade: readonly string[]
}

export function evaluateCondition(
  condition: ConditionNode,
  context: EvaluationContext,
): boolean {
  if ('all_of' in condition) {
    return condition.all_of.every((item) => evaluateCondition(item, context))
  }
  if ('any_of' in condition) {
    return condition.any_of.some((item) => evaluateCondition(item, context))
  }
  if ('not' in condition) {
    return !evaluateCondition(condition.not, context)
  }
  if ('has_clue' in condition) {
    return context.clues.includes(condition.has_clue)
  }
  if ('scene_visited' in condition) {
    return context.visitedScenes.includes(condition.scene_visited)
  }
  if ('choice_made' in condition) {
    return context.choicesMade.includes(condition.choice_made)
  }
  if ('variable_gte' in condition) {
    const [key, threshold] = condition.variable_gte
    const value = context.variables[key as keyof GameVariables]
    return typeof value === 'number' && value >= threshold
  }
  if ('variable_lte' in condition) {
    const [key, threshold] = condition.variable_lte
    const value = context.variables[key as keyof GameVariables]
    return typeof value === 'number' && value <= threshold
  }
  if ('variable_eq' in condition) {
    const [key, expected] = condition.variable_eq
    return context.variables[key as keyof GameVariables] === expected
  }
  throw new Error(`无法识别的条件：${JSON.stringify(condition)}`)
}
