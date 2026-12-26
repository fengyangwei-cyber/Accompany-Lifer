import { describe, expect, it } from 'vitest'
import type {
  CheckpointEvent,
  EngineSnapshot,
  NarrativeEngine,
} from '@/systems/narrative/engine'
import { createNarrativeEngine } from '@/systems/narrative/engine'
import type { SceneCue, SceneNode } from '@/systems/narrative/sceneLoader'
import type { SaveData } from '@/types/game'

function createHarness() {
  const snapshots: EngineSnapshot[] = []
  const cues: SceneCue[] = []
  const unlocked: string[] = []
  const checkpoints: CheckpointEvent[] = []

  const engine = createNarrativeEngine({
    hooks: {
      onSnapshot: (snapshot) => snapshots.push(snapshot),
      onCue: (cue) => cues.push(cue),
      onClueUnlocked: (clueId) => unlocked.push(clueId),
      onCheckpoint: (event) => checkpoints.push(event),
    },
  })

  return { engine, snapshots, cues, unlocked, checkpoints }
}

function makeSave(snapshot: EngineSnapshot, overrides: Partial<SaveData> = {}): SaveData {
  return {
    version: 'v0.1',
    created_at: '2026-12-26T00:00:00.000Z',
    current_scene: snapshot.sceneId,
    current_node: snapshot.nodeId,
    variables: snapshot.variables,
    clues: snapshot.clues,
    restore_state: { placed_cards: {}, played_audios: [] },
    endings_unlocked: [],
    choices_made: snapshot.choicesMade,
    visited_scenes: snapshot.visitedScenes,
    ...overrides,
  }
}

async function advanceUntil(
  engine: NarrativeEngine,
  predicate: (node: SceneNode) => boolean,
  maxSteps = 300,
): Promise<SceneNode> {
  for (let step = 0; step < maxSteps; step += 1) {
    const node = engine.getNode()
    if (node && predicate(node)) {
      return node
    }
    const moved = await engine.advance()
    if (!moved) {
      break
    }
  }
  throw new Error(`未到达预期节点，当前节点：${engine.getNode()?.id ?? '无'}`)
}

describe('叙事引擎：第一场 → 第二场垂直切片', () => {
  it('第一场追问路径：进入线索节点、写状态、到存档点 ①', async () => {
    const { engine, cues, unlocked, checkpoints } = createHarness()

    await engine.start('scene_01_arrival')
    expect(engine.getNode()?.id).toBe('scene_01_arrival.open')
    expect(engine.getSnapshot().visitedScenes).toEqual(['scene_01_arrival'])
    expect(engine.getSnapshot().variables.intervene).toBe('中')

    await advanceUntil(engine, (node) => node.type === 'choice')
    expect(engine.getNode()?.id).toBe('scene_01_arrival.choice_1_1')
    expect(engine.getAvailableOptions().map((option) => option.id)).toEqual([
      'accept_directly',
      'ask_more',
    ])
    expect(cues.some((cue) => cue.kind === 'audio' && cue.cue === 'sfx_door_hinge_rain_in')).toBe(
      true,
    )

    expect(await engine.choose('ask_more')).toBe(true)
    expect(engine.getNode()?.id).toBe('scene_01_arrival.inquiry_01')
    expect(engine.getSnapshot().variables.intervene).toBe('高')
    expect(engine.getSnapshot().choicesMade).toContain('scene_01_arrival.choice_1_1:ask_more')

    const clueNode = await advanceUntil(engine, (node) => node.type === 'clue')
    expect(clueNode.id).toBe('scene_01_arrival.clue_00_background')
    expect(engine.getSnapshot().clues).toEqual(['clue_00'])
    expect(unlocked).toEqual(['clue_00'])

    const checkpointNode = await advanceUntil(engine, (node) => node.type === 'checkpoint')
    expect(checkpointNode.id).toBe('scene_01_arrival.checkpoint_01')
    expect(checkpoints).toHaveLength(1)
    expect(checkpoints[0]!.checkpointId).toBe('checkpoint_01')
    expect(checkpoints[0]!.label).toContain('存档点 ①')
    expect(checkpoints[0]!.snapshot.variables.intervene).toBe('高')
  })

  it('第一场直接接受委托：介入倾向降低且不触发追问线索', async () => {
    const { engine, unlocked } = createHarness()
    await engine.start('scene_01_arrival')
    await advanceUntil(engine, (node) => node.type === 'choice')
    expect(await engine.choose('accept_directly')).toBe(true)

    expect(engine.getSnapshot().variables.intervene).toBe('低')
    expect(engine.getNode()?.id).toBe('scene_01_arrival.line_steward_04')

    await advanceUntil(engine, (node) => node.type === 'checkpoint')
    expect(engine.getSnapshot().clues).toEqual([])
    expect(unlocked).toEqual([])
  })

  it('存档点 ① 快照可恢复，继续推进进入第二场', async () => {
    const first = createHarness()
    await first.engine.start('scene_01_arrival')
    await advanceUntil(first.engine, (node) => node.type === 'choice')
    await first.engine.choose('ask_more')
    await advanceUntil(first.engine, (node) => node.type === 'checkpoint')

    const save = makeSave(first.engine.getSnapshot())
    expect(save.current_scene).toBe('scene_01_arrival')
    expect(save.current_node).toBe('scene_01_arrival.checkpoint_01')
    expect(save.clues).toEqual(['clue_00'])

    const restored = createHarness()
    await restored.engine.restore(save)
    expect(restored.engine.getNode()?.id).toBe('scene_01_arrival.checkpoint_01')
    expect(restored.engine.getSnapshot().variables.intervene).toBe('高')
    expect(restored.engine.getSnapshot().clues).toEqual(['clue_00'])
    expect(restored.engine.getSnapshot().choicesMade).toContain(
      'scene_01_arrival.choice_1_1:ask_more',
    )
    // 恢复不应重复触发线索解锁或 checkpoint 存档
    expect(restored.unlocked).toEqual([])
    expect(restored.checkpoints).toEqual([])

    expect(await restored.engine.advance()).toBe(true)
    expect(restored.engine.getScene()?.id).toBe('scene_02_inspection')
    expect(restored.engine.getNode()?.id).toBe('scene_02_inspection.open')
    expect(restored.engine.getSnapshot().visitedScenes).toEqual([
      'scene_01_arrival',
      'scene_02_inspection',
    ])
  })

  it('第二场：四条线索任意顺序，全部检查后解锁残缺声音，最后到存档点 ②', async () => {
    const { engine, cues, unlocked, checkpoints } = createHarness()
    await engine.start('scene_02_inspection')
    await advanceUntil(engine, (node) => node.type === 'choice')

    const hubId = 'scene_02_inspection.inspection_hub'
    expect(engine.getNode()?.id).toBe(hubId)
    expect(engine.getAvailableOptions().map((option) => option.id)).toEqual([
      'inspect_repairs',
      'inspect_grips',
      'inspect_handwriting',
      'inspect_fracture',
    ])

    // 乱序检查：握痕 → 断骨 → 字迹 → 修理痕迹
    await engine.choose('inspect_grips')
    expect((await advanceUntil(engine, (node) => node.type === 'clue')).id).toBe(
      'scene_02_inspection.clue_02_grips',
    )
    await advanceUntil(engine, (node) => node.id === hubId)
    expect(engine.getAvailableOptions().map((option) => option.id)).toEqual([
      'inspect_repairs',
      'inspect_handwriting',
      'inspect_fracture',
    ])

    await engine.choose('inspect_fracture')
    expect((await advanceUntil(engine, (node) => node.type === 'clue')).id).toBe(
      'scene_02_inspection.clue_04_fracture',
    )
    await advanceUntil(engine, (node) => node.id === hubId)

    await engine.choose('inspect_handwriting')
    expect((await advanceUntil(engine, (node) => node.type === 'clue')).id).toBe(
      'scene_02_inspection.clue_03_handwriting',
    )
    await advanceUntil(engine, (node) => node.id === hubId)

    await engine.choose('inspect_repairs')
    expect((await advanceUntil(engine, (node) => node.type === 'clue')).id).toBe(
      'scene_02_inspection.clue_01_repairs',
    )
    await advanceUntil(engine, (node) => node.id === hubId)

    // 四条基础线索齐备后，只剩下“残缺的声音”
    expect(engine.getAvailableOptions().map((option) => option.id)).toEqual(['listen_sound'])
    expect(engine.getSnapshot().clues).toEqual(
      expect.arrayContaining(['clue_01', 'clue_02', 'clue_03', 'clue_04']),
    )

    await engine.choose('listen_sound')
    const soundClue = await advanceUntil(engine, (node) => node.type === 'clue')
    expect(soundClue.id).toBe('scene_02_inspection.clue_05_incomplete_sound')
    expect(unlocked).toEqual(
      expect.arrayContaining(['clue_01', 'clue_02', 'clue_03', 'clue_04', 'clue_05']),
    )
    expect(unlocked).toHaveLength(5)
    expect(cues.some((cue) => cue.kind === 'visual' && cue.layer === 'mind')).toBe(true)

    await advanceUntil(engine, (node) => node.id === 'scene_02_inspection.choice_2_2')
    expect(cues.some((cue) => cue.kind === 'visual' && cue.layer === 'reality')).toBe(true)

    // 不存在的选项不生效
    expect(await engine.choose('not_exists')).toBe(false)
    expect(engine.getSnapshot().variables.attitude).toBeNull()

    expect(await engine.choose('doubt')).toBe(true)
    expect(engine.getSnapshot().variables.attitude).toBe('质疑')
    expect(engine.getSnapshot().choicesMade).toContain('scene_02_inspection.choice_2_2:doubt')

    const checkpointNode = await advanceUntil(engine, (node) => node.type === 'checkpoint')
    expect(checkpointNode.id).toBe('scene_02_inspection.checkpoint_02')
    expect(checkpoints).toHaveLength(1)
    expect(checkpoints[0]!.checkpointId).toBe('checkpoint_02')
    expect(checkpoints[0]!.snapshot.variables.attitude).toBe('质疑')

    // 存档点 ② 恢复后继续 → 进入第三场调查入口
    const save = makeSave(engine.getSnapshot())
    const resumed = createHarness()
    await resumed.engine.restore(save)
    expect(resumed.engine.getNode()?.id).toBe('scene_02_inspection.checkpoint_02')
    expect(resumed.engine.getSnapshot().clues).toHaveLength(5)
    expect(resumed.engine.getSnapshot().variables.attitude).toBe('质疑')

    expect(await resumed.engine.advance()).toBe(true)
    expect(resumed.engine.getScene()?.id).toBe('scene_03_investigation')
    expect(resumed.engine.getNode()?.id).toBe('scene_03_investigation.intro_stage')
    expect(resumed.engine.getSnapshot().finished).toBe(false)
    expect(await resumed.engine.advance()).toBe(true)
    expect(resumed.engine.getNode()?.id).toBe('scene_03_investigation.intro_line_aqing')
    expect(await resumed.engine.advance()).toBe(true)
    expect(resumed.engine.getNode()?.id).toBe('scene_03_investigation.stage_aqing_pressure')
    expect(await resumed.engine.advance()).toBe(true)
    expect(resumed.engine.getNode()?.id).toBe('scene_03_investigation.line_steward_refuse')
    expect(await resumed.engine.advance()).toBe(true)
    expect(resumed.engine.getNode()?.id).toBe('scene_03_investigation.hub')
  })

  it('线索检查顺序不影响最终状态与线索集合', async () => {
    const orders = [
      ['inspect_repairs', 'inspect_grips', 'inspect_handwriting', 'inspect_fracture'],
      ['inspect_handwriting', 'inspect_fracture', 'inspect_repairs', 'inspect_grips'],
    ]
    const finalClues: string[][] = []

    for (const order of orders) {
      const { engine } = createHarness()
      await engine.start('scene_02_inspection')
      await advanceUntil(engine, (node) => node.id === 'scene_02_inspection.inspection_hub')
      for (const optionId of order) {
        await engine.choose(optionId)
        await advanceUntil(engine, (node) => node.id === 'scene_02_inspection.inspection_hub')
      }
      finalClues.push([...engine.getSnapshot().clues].sort())
    }

    expect(finalClues[0]).toEqual(['clue_01', 'clue_02', 'clue_03', 'clue_04'])
    expect(finalClues[1]).toEqual(finalClues[0])
  })
})
