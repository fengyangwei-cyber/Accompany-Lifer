import cluesJson from '@content/data/clues.json'

export interface ClueDefinition {
  id: string
  number: string
  name: string
  category: string
  source_scene: string
  node_id: string
  notebook_text: string
  quote?: string
  proof?: string
  recycle?: string
  missing_impact?: string
  related_characters?: string[]
}

const catalog: readonly ClueDefinition[] = (
  cluesJson as unknown as { clues: ClueDefinition[] }
).clues
const clueMap = new Map(catalog.map((clue) => [clue.id, clue]))

export function listClues(): readonly ClueDefinition[] {
  return catalog
}

export function getClue(clueId: string): ClueDefinition | undefined {
  return clueMap.get(clueId)
}

export function getCluesByScene(sceneId: string): ClueDefinition[] {
  return catalog.filter((clue) => clue.source_scene === sceneId)
}
