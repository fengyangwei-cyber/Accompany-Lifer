import type { ConditionNode } from './conditionEvaluator'
import type { StateEffect } from './stateMutator'

export type SceneNodeType =
  | 'dialogue'
  | 'narration'
  | 'choice'
  | 'clue'
  | 'state'
  | 'memory'
  | 'restore'
  | 'composer'
  | 'rehearing'
  | 'branch'
  | 'checkpoint'
  | 'action'
  | 'ending'
  | 'audio'
  | 'visual'

export type SceneLayer = 'reality' | 'mind' | 'memory' | 'restore'

interface SceneNodeBase {
  id: string
  next?: string
  next_scene?: string
  effects?: StateEffect
  /**
   * 节点级背景覆盖（SceneBackdrop 注册表 key）。
   * 省略表示沿用上一节点/场景默认背景（粘性）；显式传空字符串表示清除覆盖、回到场景默认。
   */
  background?: string
  vignette?: 'dark' | 'cup' | 'watch' | 'rain' | 'threshold' | 'umbrella' | 'shadow' | 'shape' | 'case'
}

export interface DialogueNode extends SceneNodeBase {
  type: 'dialogue'
  speaker: string
  displayName?: string
  text: string
  direction?: string
  emotion?: string
}

export interface NarrationNode extends SceneNodeBase {
  type: 'narration'
  variant: 'stage' | 'prop' | 'card' | 'system'
  title?: string
  text?: string
  lines?: string[]
  /** 演出效果标记，由界面层消费（如 sound_cutoff：声音骤停） */
  effect?: string
}

export interface AudioNode extends SceneNodeBase {
  type: 'audio'
  cue: string
  text?: string
}

export interface VisualNode extends SceneNodeBase {
  type: 'visual'
  layer: SceneLayer
  effect?: string
  text?: string
}

export interface StateNode extends SceneNodeBase {
  type: 'state'
  effects: StateEffect
}

export interface ClueNode extends SceneNodeBase {
  type: 'clue'
  clue_id: string
  title: string
  description: string
}

export interface MemoryNode extends SceneNodeBase {
  type: 'memory'
  memory_id: string
  title?: string
  text: string
}

export interface ChoiceOptionStatus {
  done_when: ConditionNode
  done_label?: string
  pending_label?: string
}

export interface ChoiceOption {
  id: string
  text: string
  note?: string
  condition?: ConditionNode
  status?: ChoiceOptionStatus
  effects?: StateEffect
  next?: string
  next_scene?: string
}

export interface ChoiceNode extends SceneNodeBase {
  type: 'choice'
  prompt?: string
  hint?: string
  layout?: 'list' | 'grid'
  options: ChoiceOption[]
}

export interface ActionNode extends SceneNodeBase {
  type: 'action'
  prompt?: string
  hint?: string
  options: ChoiceOption[]
}

export type RestoreOutcomeKey = 'full' | 'partial' | 'wrong'

export interface RestoreOutcome {
  effects?: StateEffect
  next?: string
  next_scene?: string
  stay?: boolean
}

export interface RestoreNode extends SceneNodeBase {
  type: 'restore'
  puzzle: string
  stage: 'first' | 'truth'
  outcomes: Partial<Record<RestoreOutcomeKey, RestoreOutcome>>
}

export interface ComposerNode extends SceneNodeBase {
  type: 'composer'
  prompt?: string
  hint?: string
  next?: string
  next_scene?: string
}

/**
 * “重听”演出：先呈现物件当时信以为真的版本，补齐声音后再让同一段记忆显形。
 * 与普通旁白不同，它把“听法改变事实含义”变成玩家亲手完成的一次演出。
 */
export interface RehearingNode extends SceneNodeBase {
  type: 'rehearing'
  title: string
  eyebrow?: string
  false_label: string
  false_memory: string
  initial_sounds: string[]
  restored_sounds: string[]
  restored_audio_ids: string[]
  restore_action: string
  heard_label: string
  reveal_lines: string[]
  closing: string
  continue_label: string
}

export interface BranchCase {
  when: ConditionNode
  next?: string
  next_scene?: string
}

export interface BranchNode extends SceneNodeBase {
  type: 'branch'
  cases: BranchCase[]
}

export interface CheckpointNode extends SceneNodeBase {
  type: 'checkpoint'
  checkpoint_id: string
  label: string
}

export interface EndingNode extends SceneNodeBase {
  type: 'ending'
  ending_id?: string
}

export type SceneNode =
  | DialogueNode
  | NarrationNode
  | AudioNode
  | VisualNode
  | StateNode
  | ClueNode
  | MemoryNode
  | ChoiceNode
  | ActionNode
  | RestoreNode
  | ComposerNode
  | RehearingNode
  | BranchNode
  | CheckpointNode
  | EndingNode

export type SceneCue =
  | { kind: 'audio'; cue: string; text?: string }
  | { kind: 'visual'; layer: SceneLayer; effect?: string; text?: string }

export interface SceneMeta {
  time: string
  location: string
  lighting?: string
  audio?: string
  screen: string
  layer?: SceneLayer
}

export interface SceneDefinition {
  id: string
  title: string
  entry: string
  next_scene?: string
  meta: SceneMeta
  nodes: SceneNode[]
}

const sceneModules = import.meta.glob<SceneDefinition>('/content/scenes/*.json', {
  eager: true,
  import: 'default',
})

const sceneRegistry = new Map<string, SceneDefinition>()

for (const scene of Object.values(sceneModules)) {
  validateSceneDefinition(scene)
  sceneRegistry.set(scene.id, scene)
}

export function validateSceneDefinition(scene: SceneDefinition): void {
  if (!scene.id || !scene.title || !scene.entry || !Array.isArray(scene.nodes)) {
    throw new Error(`场景定义缺少必要字段：${JSON.stringify(scene?.id ?? scene)}`)
  }

  const nodeIds = new Set<string>()
  for (const node of scene.nodes) {
    if (!node.id) {
      throw new Error(`场景 ${scene.id} 存在缺少 id 的节点`)
    }
    if (nodeIds.has(node.id)) {
      throw new Error(`场景 ${scene.id} 存在重复节点 id：${node.id}`)
    }
    nodeIds.add(node.id)
  }

  if (!nodeIds.has(scene.entry)) {
    throw new Error(`场景 ${scene.id} 的入口节点不存在：${scene.entry}`)
  }

  for (const node of scene.nodes) {
    if (node.next && !nodeIds.has(node.next)) {
      throw new Error(`节点 ${node.id} 的 next 指向不存在的节点：${node.next}`)
    }
    if (node.type === 'choice' || node.type === 'action') {
      for (const option of node.options) {
        if (option.next && !nodeIds.has(option.next)) {
          throw new Error(`节点 ${node.id} 的选项 ${option.id} 指向不存在的节点：${option.next}`)
        }
      }
    }
    if (node.type === 'branch') {
      for (const branchCase of node.cases) {
        if (branchCase.next && !nodeIds.has(branchCase.next)) {
          throw new Error(`分支节点 ${node.id} 指向不存在的节点：${branchCase.next}`)
        }
      }
    }
    if (node.type === 'restore') {
      for (const outcome of Object.values(node.outcomes)) {
        if (outcome?.next && !nodeIds.has(outcome.next)) {
          throw new Error(`还原节点 ${node.id} 的结局分支指向不存在的节点：${outcome.next}`)
        }
      }
    }
  }
}

export function listSceneIds(): string[] {
  return [...sceneRegistry.keys()].sort()
}

export async function loadScene(sceneId: string): Promise<SceneDefinition> {
  const scene = sceneRegistry.get(sceneId)
  if (!scene) {
    throw new Error(`未找到场景：${sceneId}`)
  }
  return scene
}

export function getScene(sceneId: string): SceneDefinition | undefined {
  return sceneRegistry.get(sceneId)
}

export function getNodeById(scene: SceneDefinition, nodeId: string): SceneNode | undefined {
  return scene.nodes.find((node) => node.id === nodeId)
}
