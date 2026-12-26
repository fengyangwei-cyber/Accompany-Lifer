import type { GameVariables, RestoreState, SaveData } from '@/types/game'

export const SAVE_VERSION = 'v0.1'
export const SAVE_STORAGE_KEY = 'wanwu-confession-agency/save'
export const GALLERY_STORAGE_KEY = 'wanwu-confession-agency/gallery'

function getStorage(): Storage | null {
  try {
    if (typeof globalThis.localStorage === 'undefined') {
      return null
    }
    return globalThis.localStorage
  } catch {
    return null
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function toStringArray(value: unknown): string[] {
  if (!Array.isArray(value)) {
    return []
  }
  return value.filter((item): item is string => typeof item === 'string')
}

function parseRestoreState(value: unknown): RestoreState {
  if (!isRecord(value)) {
    return { placed_cards: {}, played_audios: [] }
  }
  const placedCards: Record<string, string | null> = {}
  if (isRecord(value.placed_cards)) {
    for (const [slot, card] of Object.entries(value.placed_cards)) {
      placedCards[slot] = typeof card === 'string' ? card : null
    }
  }
  return {
    placed_cards: placedCards,
    played_audios: toStringArray(value.played_audios),
  }
}

export function serializeSave(save: SaveData): string {
  return JSON.stringify(save, null, 2)
}

export function parseSave(json: string): SaveData | null {
  let data: unknown
  try {
    data = JSON.parse(json)
  } catch {
    return null
  }

  if (!isRecord(data)) {
    return null
  }
  if (
    typeof data.version !== 'string' ||
    typeof data.current_scene !== 'string' ||
    typeof data.current_node !== 'string' ||
    !isRecord(data.variables)
  ) {
    return null
  }

  return {
    version: data.version,
    created_at: typeof data.created_at === 'string' ? data.created_at : new Date(0).toISOString(),
    current_scene: data.current_scene,
    current_node: data.current_node,
    variables: data.variables as unknown as GameVariables,
    clues: toStringArray(data.clues),
    restore_state: parseRestoreState(data.restore_state),
    endings_unlocked: toStringArray(data.endings_unlocked),
    choices_made: toStringArray(data.choices_made),
    visited_scenes: toStringArray(data.visited_scenes),
  }
}

export function saveToLocalStorage(save: SaveData): void {
  const storage = getStorage()
  if (!storage) {
    throw new Error('当前环境无法访问 localStorage')
  }
  storage.setItem(SAVE_STORAGE_KEY, serializeSave(save))
}

export function loadFromLocalStorage(): SaveData | null {
  const storage = getStorage()
  if (!storage) {
    return null
  }
  const raw = storage.getItem(SAVE_STORAGE_KEY)
  return raw ? parseSave(raw) : null
}

export function clearLocalStorageSave(): void {
  getStorage()?.removeItem(SAVE_STORAGE_KEY)
}

export function loadGallery(): string[] {
  const storage = getStorage()
  if (!storage) {
    return []
  }
  const raw = storage.getItem(GALLERY_STORAGE_KEY)
  if (!raw) {
    return []
  }
  try {
    return toStringArray(JSON.parse(raw))
  } catch {
    return []
  }
}

export function saveGallery(endings: readonly string[]): void {
  const storage = getStorage()
  if (!storage) {
    return
  }
  storage.setItem(GALLERY_STORAGE_KEY, JSON.stringify([...new Set(endings)]))
}

export function clearGallery(): void {
  getStorage()?.removeItem(GALLERY_STORAGE_KEY)
}
