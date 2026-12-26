import { describe, expect, it } from 'vitest'
import { visibleOptionNote } from '@/systems/content/playerCopy'
import { listSceneIds, loadScene } from '@/systems/narrative/sceneLoader'

/**
 * 选项提示清理 v0.4 回归：
 * 玩家可见的选项小字只保留 10 条（序章探索 3、A 线想象画面 3、B 线提问条件 1、第四场还原操作 3），
 * 不允许出现后果预告、情绪预判或主题判决类措辞。
 */
const KEPT_IDS = [
  'scene_00_prologue:listen_clock',
  'scene_00_prologue:listen_cup',
  'scene_00_prologue:listen_lamp',
  'scene_03_investigation_a:lean_xiaoman',
  'scene_03_investigation_a:lean_guoping',
  'scene_03_investigation_a:lean_middle',
  'scene_03_investigation_b:talk_father',
  'scene_04_restore:follow_aqing',
  'scene_04_restore:try_self',
  'scene_04_restore:proceed',
]

const PREVIEW_WORDS = ['结局', '好感', '执念', '会不会', '她会', '他会', '伦理', '正确答案', '松一口气', '一愣', '说服你']

describe('选项提示清理 v0.4', () => {
  it('玩家可见的选项 note 只剩 10 条，且都为操作、画面或探索引导', async () => {
    const visible: string[] = []
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type !== 'choice' && node.type !== 'action') continue
        for (const option of node.options) {
          const shown = visibleOptionNote(option.note)
          if (!shown) continue
          visible.push(`${sceneId}:${option.id}`)
          for (const word of PREVIEW_WORDS) {
            expect(shown, `${sceneId}:${option.id}`).not.toContain(word)
          }
        }
      }
    }
    expect(visible.sort()).toEqual([...KEPT_IDS].sort())
  })

  it('每个选项仍然有可读的文本与去向，删除 note 不影响选择链路', async () => {
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type !== 'choice' && node.type !== 'action') continue
        for (const option of node.options) {
          expect(option.text.trim().length, `${sceneId}:${option.id}`).toBeGreaterThan(0)
          const hasNext = Boolean(option.next) || Boolean(option.next_scene)
          expect(hasNext, `${sceneId}:${option.id}`).toBe(true)
        }
      }
    }
  })

  it('第六场四个最终行动不再附带作者判决式提示', async () => {
    const scene = await loadScene('scene_06_intervention')
    const action = scene.nodes.find((node) => node.id === 'scene_06_intervention.final_action')
    expect(action?.type).toBe('action')
    if (action?.type === 'action') {
      expect(action.options).toHaveLength(4)
      for (const option of action.options) {
        expect(visibleOptionNote(option.note), option.id).toBe('')
      }
    }
  })
})
