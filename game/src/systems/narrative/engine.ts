import type { GameVariables, SaveData } from '@/types/game'
import { evaluateCondition } from './conditionEvaluator'
import type {
  BranchNode,
  ChoiceOption,
  RestoreOutcomeKey,
  SceneCue,
  SceneDefinition,
  SceneNode,
} from './sceneLoader'
import { getNodeById, loadScene as defaultLoadScene } from './sceneLoader'
import type { StateEffect } from './stateMutator'
import { applyEffects, createInitialVariables } from './stateMutator'

export interface EngineSnapshot {
  sceneId: string
  nodeId: string
  variables: GameVariables
  clues: string[]
  choicesMade: string[]
  visitedScenes: string[]
  finished: boolean
}

export interface CheckpointEvent {
  checkpointId: string
  label: string
  snapshot: EngineSnapshot
}

export interface EngineHooks {
  onSnapshot?: (snapshot: EngineSnapshot) => void
  onCue?: (cue: SceneCue) => void
  onClueUnlocked?: (clueId: string, nodeId: string) => void
  onCheckpoint?: (event: CheckpointEvent) => void
}

export interface NarrativeEngineOptions {
  loadScene?: (sceneId: string) => Promise<SceneDefinition>
  hooks?: EngineHooks
}

export interface NarrativeEngine {
  start(sceneId: string): Promise<void>
  restore(save: SaveData): Promise<void>
  getScene(): SceneDefinition | undefined
  getNode(): SceneNode | undefined
  getSnapshot(): EngineSnapshot
  getAvailableOptions(): ChoiceOption[]
  advance(): Promise<boolean>
  choose(optionId: string): Promise<boolean>
  completeComposer(moduleIds: string[]): Promise<boolean>
  completeRestore(outcomeKey: RestoreOutcomeKey): Promise<boolean>
}

type NextTarget =
  | { kind: 'node'; nodeId: string }
  | { kind: 'scene'; sceneId: string }
  | { kind: 'finish' }

const ADVANCEABLE_NODE_TYPES: ReadonlySet<string> = new Set([
  'dialogue',
  'narration',
  'clue',
  'memory',
  'rehearing',
  'checkpoint',
])

function cloneVariables(variables: GameVariables): GameVariables {
  return { ...variables, message_modules: [...variables.message_modules] }
}

function createEmptySnapshot(): EngineSnapshot {
  return {
    sceneId: '',
    nodeId: '',
    variables: createInitialVariables(),
    clues: [],
    choicesMade: [],
    visitedScenes: [],
    finished: false,
  }
}

function cloneSnapshot(snapshot: EngineSnapshot): EngineSnapshot {
  return {
    sceneId: snapshot.sceneId,
    nodeId: snapshot.nodeId,
    variables: cloneVariables(snapshot.variables),
    clues: [...snapshot.clues],
    choicesMade: [...snapshot.choicesMade],
    visitedScenes: [...snapshot.visitedScenes],
    finished: snapshot.finished,
  }
}

export function createNarrativeEngine(options: NarrativeEngineOptions = {}): NarrativeEngine {
  const loadScene = options.loadScene ?? defaultLoadScene
  const hooks = options.hooks ?? {}

  let scene: SceneDefinition | undefined
  let node: SceneNode | undefined
  let state: EngineSnapshot = createEmptySnapshot()

  function emitSnapshot() {
    hooks.onSnapshot?.(cloneSnapshot(state))
  }

  function resolveNextTarget(current: SceneNode): NextTarget {
    if (current.next) {
      return { kind: 'node', nodeId: current.next }
    }
    if (current.next_scene) {
      return { kind: 'scene', sceneId: current.next_scene }
    }
    if (scene?.next_scene) {
      return { kind: 'scene', sceneId: scene.next_scene }
    }
    return { kind: 'finish' }
  }

  function evaluationContext() {
    return {
      clues: state.clues,
      variables: state.variables,
      visitedScenes: state.visitedScenes,
      choicesMade: state.choicesMade,
    }
  }

  function evaluateBranchTarget(candidate: BranchNode): NextTarget {
    const context = evaluationContext()
    for (const branchCase of candidate.cases) {
      if (!evaluateCondition(branchCase.when, context)) {
        continue
      }
      if (branchCase.next) {
        return { kind: 'node', nodeId: branchCase.next }
      }
      if (branchCase.next_scene) {
        return { kind: 'scene', sceneId: branchCase.next_scene }
      }
      return resolveNextTarget(candidate)
    }
    return resolveNextTarget(candidate)
  }

  function recordChoice(choiceKey: string) {
    if (!state.choicesMade.includes(choiceKey)) {
      state.choicesMade.push(choiceKey)
    }
  }

  async function followTarget(target: NextTarget, finishedNodeId: string): Promise<boolean> {
    if (target.kind === 'node') {
      await enterNodeLoop(target.nodeId)
      return true
    }
    if (target.kind === 'scene') {
      await enterScene(target.sceneId)
      return true
    }
    finishSession(finishedNodeId)
    return true
  }

  function applyStateEffects(effects: StateEffect | undefined, sourceNodeId: string) {
    if (!effects) {
      return
    }
    const result = applyEffects(state.variables, effects)
    state.variables = result.variables
    for (const clueId of result.addedClues) {
      if (!state.clues.includes(clueId)) {
        state.clues.push(clueId)
        hooks.onClueUnlocked?.(clueId, sourceNodeId)
      }
    }
  }

  function finishSession(lastNodeId: string) {
    state.finished = true
    state.nodeId = lastNodeId
    emitSnapshot()
  }

  async function enterScene(sceneId: string): Promise<void> {
    const nextScene = await loadScene(sceneId)
    scene = nextScene
    state.sceneId = nextScene.id
    state.finished = false
    if (!state.visitedScenes.includes(nextScene.id)) {
      state.visitedScenes.push(nextScene.id)
    }
    await enterNodeLoop(nextScene.entry)
  }

  async function enterNodeLoop(startNodeId: string): Promise<void> {
    let pendingNodeId: string | undefined = startNodeId

    while (pendingNodeId) {
      if (!scene) {
        throw new Error('尚未加载场景')
      }
      const candidate = getNodeById(scene, pendingNodeId)
      if (!candidate) {
        throw new Error(`场景 ${scene.id} 中不存在节点：${pendingNodeId}`)
      }

      if (candidate.type === 'audio') {
        hooks.onCue?.({ kind: 'audio', cue: candidate.cue, text: candidate.text })
        const target = resolveNextTarget(candidate)
        if (target.kind === 'node') {
          pendingNodeId = target.nodeId
          continue
        }
        if (target.kind === 'scene') {
          await enterScene(target.sceneId)
          return
        }
        finishSession(candidate.id)
        return
      }

      if (candidate.type === 'visual') {
        hooks.onCue?.({
          kind: 'visual',
          layer: candidate.layer,
          effect: candidate.effect,
          text: candidate.text,
        })
        const target = resolveNextTarget(candidate)
        if (target.kind === 'node') {
          pendingNodeId = target.nodeId
          continue
        }
        if (target.kind === 'scene') {
          await enterScene(target.sceneId)
          return
        }
        finishSession(candidate.id)
        return
      }

      if (candidate.type === 'state') {
        applyStateEffects(candidate.effects, candidate.id)
        const target = resolveNextTarget(candidate)
        if (target.kind === 'node') {
          pendingNodeId = target.nodeId
          continue
        }
        if (target.kind === 'scene') {
          await enterScene(target.sceneId)
          return
        }
        finishSession(candidate.id)
        return
      }

      if (candidate.type === 'branch') {
        const target = evaluateBranchTarget(candidate)
        if (target.kind === 'node') {
          pendingNodeId = target.nodeId
          continue
        }
        if (target.kind === 'scene') {
          await enterScene(target.sceneId)
          return
        }
        finishSession(candidate.id)
        return
      }

      node = candidate
      state.nodeId = candidate.id
      applyStateEffects(candidate.effects, candidate.id)
      emitSnapshot()
      if (candidate.type === 'checkpoint') {
        hooks.onCheckpoint?.({
          checkpointId: candidate.checkpoint_id,
          label: candidate.label,
          snapshot: cloneSnapshot(state),
        })
      }
      return
    }

    finishSession(state.nodeId)
  }

  function getAvailableOptions(): ChoiceOption[] {
    if (!node || (node.type !== 'choice' && node.type !== 'action')) {
      return []
    }
    const context = evaluationContext()
    return node.options.filter(
      (option) => !option.condition || evaluateCondition(option.condition, context),
    )
  }

  async function start(sceneId: string): Promise<void> {
    scene = undefined
    node = undefined
    state = createEmptySnapshot()
    await enterScene(sceneId)
  }

  async function restore(save: SaveData): Promise<void> {
    scene = undefined
    node = undefined
    state = {
      sceneId: save.current_scene,
      nodeId: save.current_node,
      variables: cloneVariables(save.variables),
      clues: [...save.clues],
      choicesMade: [...(save.choices_made ?? [])],
      visitedScenes: [...(save.visited_scenes ?? [])],
      finished: false,
    }

    const restoredScene = await loadScene(save.current_scene)
    const restoredNode = getNodeById(restoredScene, save.current_node)
    if (!restoredNode) {
      throw new Error(`存档指向的节点不存在：${save.current_scene} / ${save.current_node}`)
    }

    scene = restoredScene
    node = restoredNode
    if (!state.visitedScenes.includes(restoredScene.id)) {
      state.visitedScenes.push(restoredScene.id)
    }
    emitSnapshot()
  }

  async function advance(): Promise<boolean> {
    if (!scene || !node || state.finished) {
      return false
    }
    if (!ADVANCEABLE_NODE_TYPES.has(node.type)) {
      return false
    }

    return followTarget(resolveNextTarget(node), node.id)
  }

  async function choose(optionId: string): Promise<boolean> {
    if (!scene || !node || state.finished) {
      return false
    }
    if (node.type !== 'choice' && node.type !== 'action') {
      return false
    }

    const option = getAvailableOptions().find((item) => item.id === optionId)
    if (!option) {
      return false
    }

    recordChoice(`${node.id}:${option.id}`)
    applyStateEffects(option.effects, node.id)

    const target: NextTarget = option.next
      ? { kind: 'node', nodeId: option.next }
      : option.next_scene
        ? { kind: 'scene', sceneId: option.next_scene }
        : resolveNextTarget(node)

    return followTarget(target, node.id)
  }

  async function completeComposer(moduleIds: string[]): Promise<boolean> {
    if (!scene || !node || state.finished) {
      return false
    }
    if (node.type !== 'composer') {
      return false
    }

    recordChoice(`${node.id}:${moduleIds.join('+')}`)
    applyStateEffects({ message_modules: [...moduleIds] }, node.id)
    return followTarget(resolveNextTarget(node), node.id)
  }

  async function completeRestore(outcomeKey: RestoreOutcomeKey): Promise<boolean> {
    if (!scene || !node || state.finished) {
      return false
    }
    if (node.type !== 'restore') {
      return false
    }

    const outcome = node.outcomes[outcomeKey]
    if (!outcome) {
      return false
    }

    recordChoice(`${node.id}:${outcomeKey}`)
    applyStateEffects(outcome.effects, node.id)

    if (outcome.stay) {
      emitSnapshot()
      return true
    }

    const target: NextTarget = outcome.next
      ? { kind: 'node', nodeId: outcome.next }
      : outcome.next_scene
        ? { kind: 'scene', sceneId: outcome.next_scene }
        : resolveNextTarget(node)

    return followTarget(target, node.id)
  }

  return {
    start,
    restore,
    getScene: () => scene,
    getNode: () => node,
    getSnapshot: () => cloneSnapshot(state),
    getAvailableOptions,
    advance,
    choose,
    completeComposer,
    completeRestore,
  }
}
