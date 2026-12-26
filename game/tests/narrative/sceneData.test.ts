import { describe, expect, it } from 'vitest'
import { getClue, listClues } from '@/systems/content/clueCatalog'
import { listSceneIds, loadScene } from '@/systems/narrative/sceneLoader'

describe('场景数据与线索册一致性', () => {
  it('已注册序章与第一案共十个场景', () => {
    expect(listSceneIds()).toEqual([
      'scene_00_prologue',
      'scene_01_arrival',
      'scene_02_inspection',
      'scene_03_investigation',
      'scene_03_investigation_a',
      'scene_03_investigation_b',
      'scene_03_investigation_c',
      'scene_04_restore',
      'scene_05_recommit',
      'scene_06_intervention',
    ])
  })

  it('线索册包含全部 19 条线索（0–6、A1/A2、B1–B6、C1–C4）', () => {
    expect(listClues().map((clue) => clue.id)).toEqual([
      'clue_00',
      'clue_01',
      'clue_02',
      'clue_03',
      'clue_04',
      'clue_05',
      'clue_A1',
      'clue_A2',
      'clue_B1',
      'clue_B2',
      'clue_B3',
      'clue_B4',
      'clue_B5',
      'clue_B6',
      'clue_C1',
      'clue_C2',
      'clue_C3',
      'clue_C4',
      'clue_06',
    ])
  })

  it('每个线索节点的 clue_id、标题、描述与线索册一致，且写入 add_clues', async () => {
    let clueNodeCount = 0

    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type !== 'clue') {
          continue
        }
        clueNodeCount += 1
        const clue = getClue(node.clue_id)
        expect(clue, node.id).toBeDefined()
        expect(node.title).toBe(clue!.name)
        expect(node.description).toBe(clue!.notebook_text)
        expect(node.effects?.add_clues).toContain(node.clue_id)
      }
    }

    expect(clueNodeCount).toBe(19)
  })

  it('每条线索的 source_scene 与 node_id 都能对回场景节点', async () => {
    for (const clue of listClues()) {
      const scene = await loadScene(clue.source_scene)
      const node = scene.nodes.find((item) => item.id === clue.node_id)
      expect(node?.type).toBe('clue')
      if (node?.type === 'clue') {
        expect(node.clue_id).toBe(clue.id)
      }
    }
  })

  it('场景内所有节点都可以从入口到达', async () => {
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      const byId = new Map(scene.nodes.map((node) => [node.id, node]))
      const seen = new Set<string>()
      const queue = [scene.entry]

      while (queue.length > 0) {
        const id = queue.shift()!
        if (seen.has(id)) {
          continue
        }
        seen.add(id)
        const node = byId.get(id)
        expect(node, `节点不存在：${id}`).toBeDefined()
        if (!node) {
          continue
        }
        if (node.next) {
          queue.push(node.next)
        }
        if (node.type === 'choice' || node.type === 'action') {
          for (const option of node.options) {
            if (option.next) {
              queue.push(option.next)
            }
          }
        }
        if (node.type === 'branch') {
          for (const branchCase of node.cases) {
            if (branchCase.next) {
              queue.push(branchCase.next)
            }
          }
        }
        if (node.type === 'restore') {
          for (const outcome of Object.values(node.outcomes)) {
            if (outcome?.next) {
              queue.push(outcome.next)
            }
          }
        }
      }

      expect(seen.size, `${sceneId} 存在不可达节点`).toBe(scene.nodes.length)
    }
  })
})
