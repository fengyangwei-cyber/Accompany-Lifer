import { defineStore } from 'pinia'
import type {
  ActionNode,
  ChoiceNode,
  SceneNode,
} from '@/systems/narrative/sceneLoader'

/** 对话历史条目的视觉分组：决定名牌与文字强调色，与对话框保持同一套分色。 */
export type HistoryTone = 'aqing' | 'guest' | 'steward' | 'fragment' | 'neutral' | 'choice'

export interface HistoryEntry {
  /** 场次 + 节点（选择额外带选项）组成的去重键 */
  key: string
  nodeId: string
  kind: 'dialogue' | 'narration' | 'memory' | 'choice'
  /** 直接可显示的名牌文本：角色名 / 旁白 / 我的选择 */
  speaker: string
  tone: HistoryTone
  direction?: string
  text: string
}

function joinNarrationText(node: { text?: string; lines?: string[] }): string {
  return [node.text ?? '', ...(node.lines ?? [])].filter(Boolean).join('\n')
}

function dialogueTone(node: Extract<SceneNode, { type: 'dialogue' }>): HistoryTone {
  if (node.direction?.includes('声音碎片')) {
    return 'fragment'
  }
  if (node.displayName) {
    return 'guest'
  }
  if (node.speaker === '阿倾') {
    return 'aqing'
  }
  if (node.speaker === '主理人') {
    return 'steward'
  }
  return 'guest'
}

/**
 * 当前片段（场）的对话回看记录。
 * 只保存玩家已经看到的节点，不读取未走到的分支；切场或开新游戏时清空。
 */
export const useDialogueHistoryStore = defineStore('dialogueHistory', {
  state: () => ({
    sceneId: '' as string,
    entries: [] as HistoryEntry[],
  }),
  getters: {
    count: (state) => state.entries.length,
  },
  actions: {
    /** 切场时清空；同一场重复调用不动 */
    syncScene(sceneId: string) {
      if (sceneId === this.sceneId) {
        return
      }
      this.sceneId = sceneId
      this.entries = []
    },
    reset() {
      this.sceneId = ''
      this.entries = []
    },
    recordNode(sceneId: string, node: SceneNode) {
      let entry: Omit<HistoryEntry, 'key' | 'nodeId'> | null = null

      if (node.type === 'dialogue') {
        const fragment = dialogueTone(node) === 'fragment'
        entry = {
          kind: 'dialogue',
          speaker: fragment
            ? `声音碎片 · ${node.speaker}`
            : (node.displayName ?? node.speaker),
          tone: dialogueTone(node),
          direction: fragment ? undefined : node.direction,
          text: node.text,
        }
      } else if (node.type === 'narration') {
        const text = joinNarrationText(node)
        if (!text) {
          return
        }
        entry = {
          kind: 'narration',
          speaker: '旁白',
          tone: 'neutral',
          text,
        }
      } else if (node.type === 'memory') {
        entry = {
          kind: 'memory',
          speaker: node.title ?? '旧物记忆',
          tone: 'neutral',
          text: node.text,
        }
      }

      if (!entry) {
        return
      }

      const key = `${sceneId}:${node.id}`
      // 引擎每次快照都会回调，同一节点连续回调不重复入列
      if (this.entries.length > 0 && this.entries[this.entries.length - 1]!.key === key) {
        return
      }
      this.entries.push({ ...entry, key, nodeId: node.id })
    },
    recordChoice(node: ChoiceNode | ActionNode, optionId: string, optionText: string) {
      const key = `choice:${node.id}:${optionId}`
      const last = this.entries[this.entries.length - 1]
      if (last && last.key === key) {
        return
      }
      this.entries.push({
        key,
        nodeId: node.id,
        kind: 'choice',
        speaker: '我的选择',
        tone: 'choice',
        text: optionText,
      })
    },
  },
})
