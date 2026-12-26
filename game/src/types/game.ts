export type TrustLevel = '低' | '中' | '高'
export type TruthLevel = 0 | 1 | 2
export type CognitionLevel = 0 | 1 | 2 | 3
export type RepairStyle = '全新' | '保留旧痕'
export type FinalAction = 'A' | 'B' | 'C' | 'D'
export type Attitude = '质疑' | '认同' | '中立'

export interface GameVariables {
  truth_level: TruthLevel
  rapport_C: TrustLevel
  rapport_B: TrustLevel
  intervene: TrustLevel
  cognition: CognitionLevel
  repair_style: RepairStyle
  attitude: Attitude | null
  final_action: FinalAction | null
  message_modules: string[]
  invite_retry_succeeded: boolean
}

export interface RestoreState {
  placed_cards: Record<string, string | null>
  played_audios: string[]
}

export interface SaveData {
  version: string
  created_at: string
  current_scene: string
  current_node: string
  variables: GameVariables
  clues: string[]
  restore_state: RestoreState
  endings_unlocked: string[]
  choices_made: string[]
  visited_scenes: string[]
}
