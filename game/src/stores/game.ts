import { computed, ref, shallowRef } from 'vue'
import { defineStore } from 'pinia'
import type { ClueDefinition } from '@/systems/content/clueCatalog'
import { getClue, listClues } from '@/systems/content/clueCatalog'
import {
  getMessageModule,
  orderMessageModules,
} from '@/systems/content/messageCatalog'
import { getRestorePuzzle } from '@/systems/content/restoreCatalog'
import type {
  EndingInput,
  EndingResolution,
} from '@/systems/endings/endingResolver'
import { resolveEnding } from '@/systems/endings/endingResolver'
import type { EvaluationContext } from '@/systems/narrative/conditionEvaluator'
import { evaluateCondition } from '@/systems/narrative/conditionEvaluator'
import type {
  CheckpointEvent,
  EngineSnapshot,
  NarrativeEngine,
} from '@/systems/narrative/engine'
import { createNarrativeEngine } from '@/systems/narrative/engine'
import type {
  ChoiceOption,
  RestoreOutcomeKey,
  SceneCue,
  SceneDefinition,
  SceneLayer,
  SceneNode,
} from '@/systems/narrative/sceneLoader'
import { createInitialVariables } from '@/systems/narrative/stateMutator'
import type { RestoreEvaluation } from '@/systems/restore/restorePuzzle'
import { evaluateRestoreSequence } from '@/systems/restore/restorePuzzle'
import {
  SAVE_VERSION,
  loadFromLocalStorage,
  loadGallery,
  saveGallery,
  saveToLocalStorage,
} from '@/systems/save/saveManager'
import type { GameVariables, RestoreState, SaveData } from '@/types/game'
import { useCluesStore } from './clues'
import { useDialogueHistoryStore } from './dialogueHistory'

export interface CheckpointInfo {
  id: string
  label: string
  savedAt: string
}

export interface OptionStatusView {
  done: boolean
  label: string
}

export interface RestoreSubmissionResult extends RestoreEvaluation {}

const SCREEN_ROUTES: Record<string, string> = {
  office: '/office',
  workbench: '/workbench',
  investigation: '/investigation',
  memory: '/memory',
  restore: '/restore',
  recommit: '/recommit',
  message: '/message',
  ending: '/ending',
}

const INITIAL_SCENE_ID = 'scene_00_prologue'

export const useGameStore = defineStore('game', () => {
  const cluesStore = useCluesStore()
  const dialogueHistory = useDialogueHistoryStore()

  const sceneId = ref('')
  const nodeId = ref('')
  const scene = shallowRef<SceneDefinition | null>(null)
  const node = shallowRef<SceneNode | null>(null)
  const variables = ref<GameVariables>(createInitialVariables())
  const clueIds = ref<string[]>([])
  const choicesMade = ref<string[]>([])
  const visitedScenes = ref<string[]>([])
  const availableOptions = shallowRef<ChoiceOption[]>([])
  const finished = ref(false)
  const currentLayer = ref<SceneLayer>('reality')
  const lastCue = shallowRef<SceneCue | null>(null)
  const lastUnlockedClueId = ref<string | null>(null)
  const lastSavedAt = ref<string | null>(null)
  const savedCheckpoint = ref<CheckpointInfo | null>(null)
  const notice = ref<string | null>(null)
  const hasSave = ref(false)
  const savedAt = ref<string | null>(null)
  const restoreState = ref<RestoreState>({ placed_cards: {}, played_audios: [] })
  const endingsUnlocked = ref<string[]>([])
  const endingResolution = ref<EndingResolution | null>(null)

  let noticeTimer: ReturnType<typeof setTimeout> | null = null

  function showNotice(message: string) {
    notice.value = message
    if (noticeTimer) {
      clearTimeout(noticeTimer)
    }
    noticeTimer = setTimeout(() => {
      notice.value = null
    }, 3200)
  }

  function buildSaveData(snapshot: EngineSnapshot): SaveData {
    return {
      version: SAVE_VERSION,
      created_at: new Date().toISOString(),
      current_scene: snapshot.sceneId,
      current_node: snapshot.nodeId,
      variables: {
        ...snapshot.variables,
        message_modules: [...snapshot.variables.message_modules],
      },
      clues: [...snapshot.clues],
      restore_state: {
        placed_cards: { ...restoreState.value.placed_cards },
        played_audios: [...restoreState.value.played_audios],
      },
      endings_unlocked: [...endingsUnlocked.value],
      choices_made: [...snapshot.choicesMade],
      visited_scenes: [...snapshot.visitedScenes],
    }
  }

  function buildEndingInput(): EndingInput {
    const current = variables.value
    return {
      final_action: current.final_action,
      truth_level: current.truth_level,
      rapport_C: current.rapport_C,
      rapport_B: current.rapport_B,
      intervene: current.intervene,
      message_modules: [...current.message_modules],
      repair_style: current.repair_style,
      clues: [...clueIds.value],
      message_tone: 'warm',
      invite_retry_succeeded: current.invite_retry_succeeded,
    }
  }

  function finalizeEnding() {
    const resolution = resolveEnding(buildEndingInput())
    endingResolution.value = resolution
    if (!endingsUnlocked.value.includes(resolution.ending_id)) {
      endingsUnlocked.value = [...endingsUnlocked.value, resolution.ending_id]
      saveGallery(endingsUnlocked.value)
    }
  }

  function applySnapshot(snapshot: EngineSnapshot) {
    const sceneChanged = snapshot.sceneId !== sceneId.value
    sceneId.value = snapshot.sceneId
    nodeId.value = snapshot.nodeId
    variables.value = snapshot.variables
    clueIds.value = [...snapshot.clues]
    cluesStore.setClues(snapshot.clues)
    choicesMade.value = [...snapshot.choicesMade]
    visitedScenes.value = [...snapshot.visitedScenes]
    finished.value = snapshot.finished
    scene.value = engine.getScene() ?? null
    node.value = engine.getNode() ?? null
    availableOptions.value = engine.getAvailableOptions()
    if (sceneChanged) {
      currentLayer.value = scene.value?.meta.layer ?? 'reality'
      lastCue.value = null
    }
    if (snapshot.sceneId) {
      dialogueHistory.syncScene(snapshot.sceneId)
      if (node.value) {
        dialogueHistory.recordNode(snapshot.sceneId, node.value)
      }
    }
    if (node.value?.type === 'ending') {
      finalizeEnding()
    }
  }

  const engine: NarrativeEngine = createNarrativeEngine({
    hooks: {
      onSnapshot: applySnapshot,
      onCue(cue) {
        lastCue.value = cue
        if (cue.kind === 'visual') {
          currentLayer.value = cue.layer
        }
      },
      onClueUnlocked(clueId) {
        lastUnlockedClueId.value = clueId
      },
      onCheckpoint(event: CheckpointEvent) {
        const save = buildSaveData(event.snapshot)
        try {
          saveToLocalStorage(save)
          lastSavedAt.value = save.created_at
          savedAt.value = save.created_at
          savedCheckpoint.value = {
            id: event.checkpointId,
            label: event.label,
            savedAt: save.created_at,
          }
          hasSave.value = true
          showNotice(`${event.label} · 已自动保存`)
        } catch {
          showNotice('自动保存失败：无法写入本地存储')
        }
      },
    },
  })

  const screenRoute = computed(() => {
    if (node.value?.type === 'ending') {
      return '/ending'
    }
    const screen = scene.value?.meta.screen
    return screen ? (SCREEN_ROUTES[screen] ?? '/office') : '/'
  })

  const evaluationContext = computed<EvaluationContext>(() => ({
    clues: clueIds.value,
    variables: variables.value,
    visitedScenes: visitedScenes.value,
    choicesMade: choicesMade.value,
  }))

  const optionStatuses = computed<Record<string, OptionStatusView>>(() => {
    const statuses: Record<string, OptionStatusView> = {}
    for (const option of availableOptions.value) {
      if (!option.status) {
        continue
      }
      const done = evaluateCondition(option.status.done_when, evaluationContext.value)
      statuses[option.id] = {
        done,
        label: done
          ? (option.status.done_label ?? '已完成')
          : (option.status.pending_label ?? '未完成'),
      }
    }
    return statuses
  })

  const clueDefinitions = computed<ClueDefinition[]>(() =>
    clueIds.value
      .map((clueId) => getClue(clueId))
      .filter((clue): clue is ClueDefinition => Boolean(clue)),
  )

  const allClueDefinitions = computed(() => listClues())

  const lastUnlockedClue = computed(() =>
    lastUnlockedClueId.value ? getClue(lastUnlockedClueId.value) ?? null : null,
  )

  const isAdvanceable = computed(() => {
    const type = node.value?.type
    return (
      type === 'dialogue' ||
      type === 'narration' ||
      type === 'clue' ||
      type === 'memory' ||
      type === 'rehearing' ||
      type === 'checkpoint'
    )
  })

  function refreshGallery() {
    endingsUnlocked.value = [...new Set([...endingsUnlocked.value, ...loadGallery()])]
  }

  function refreshSaveInfo() {
    const save = loadFromLocalStorage()
    hasSave.value = Boolean(save)
    savedAt.value = save?.created_at ?? null
    refreshGallery()
  }

  async function startNewGame() {
    cluesStore.reset()
    dialogueHistory.reset()
    restoreState.value = { placed_cards: {}, played_audios: [] }
    lastUnlockedClueId.value = null
    savedCheckpoint.value = null
    lastSavedAt.value = null
    endingResolution.value = null
    await engine.start(INITIAL_SCENE_ID)
  }

  async function continueGame(): Promise<boolean> {
    const save = loadFromLocalStorage()
    if (!save) {
      return false
    }
    restoreState.value = {
      placed_cards: { ...save.restore_state.placed_cards },
      played_audios: [...save.restore_state.played_audios],
    }
    endingsUnlocked.value = [...new Set([...save.endings_unlocked, ...loadGallery()])]
    endingResolution.value = null
    await engine.restore(save)
    lastSavedAt.value = save.created_at
    savedAt.value = save.created_at
    if (node.value?.type === 'checkpoint') {
      savedCheckpoint.value = {
        id: node.value.checkpoint_id,
        label: node.value.label,
        savedAt: save.created_at,
      }
    }
    return true
  }

  async function advance() {
    return engine.advance()
  }

  async function choose(optionId: string) {
    const current = node.value
    const option = availableOptions.value.find((candidate) => candidate.id === optionId)
    if (current && option && (current.type === 'choice' || current.type === 'action')) {
      dialogueHistory.recordChoice(current, optionId, option.text)
    }
    return engine.choose(optionId)
  }

  async function submitComposer(moduleIds: string[]): Promise<boolean> {
    const current = node.value
    if (!current || current.type !== 'composer') {
      return false
    }
    const ordered = orderMessageModules(moduleIds)
    if (ordered.length === 0 || ordered.some((id) => !getMessageModule(id))) {
      return false
    }
    return engine.completeComposer(ordered)
  }

  async function submitRestore(sequence: string[]): Promise<RestoreSubmissionResult | null> {
    const current = node.value
    if (!current || current.type !== 'restore') {
      return null
    }
    const puzzle = getRestorePuzzle(current.puzzle)
    const ordered = [...sequence]
    const evaluation = evaluateRestoreSequence(
      ordered,
      {
        correctSequence: puzzle.correct_sequence,
        soundCards: puzzle.sound_cards,
        truthConditions: puzzle.truth_conditions,
      },
      evaluationContext.value,
    )

    restoreState.value = {
      placed_cards: Object.fromEntries(
        ordered.map((cardId, index) => [`step_${index + 1}`, cardId]),
      ),
      played_audios: ordered,
    }

    const outcome = current.outcomes[evaluation.outcome]
    if (!outcome) {
      throw new Error(`还原节点 ${current.id} 缺少 ${evaluation.outcome} 结果分支`)
    }

    await engine.completeRestore(evaluation.outcome as RestoreOutcomeKey)
    return { ...evaluation }
  }

  async function skipRestore(): Promise<boolean> {
    const current = node.value
    if (!current || current.type !== 'restore' || !current.outcomes.partial) {
      return false
    }
    restoreState.value = {
      ...restoreState.value,
      placed_cards: {},
      played_audios: [...restoreState.value.played_audios],
    }
    return engine.completeRestore('partial')
  }

  function dismissNotice() {
    notice.value = null
  }

  return {
    sceneId,
    nodeId,
    scene,
    node,
    variables,
    clueIds,
    choicesMade,
    visitedScenes,
    availableOptions,
    optionStatuses,
    finished,
    currentLayer,
    lastCue,
    lastUnlockedClue,
    lastSavedAt,
    savedCheckpoint,
    notice,
    hasSave,
    savedAt,
    restoreState,
    endingsUnlocked,
    endingResolution,
    screenRoute,
    clueDefinitions,
    allClueDefinitions,
    isAdvanceable,
    refreshGallery,
    refreshSaveInfo,
    startNewGame,
    continueGame,
    advance,
    choose,
    submitComposer,
    submitRestore,
    skipRestore,
    dismissNotice,
  }
})
