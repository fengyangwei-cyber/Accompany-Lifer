import { describe, expect, it } from 'vitest'
import { listSceneIds, loadScene } from '@/systems/narrative/sceneLoader'

/**
 * 台词声纹回归（去 AI 味 v0.2）：
 * 1. 论文腔/主题词/客服腔不得回潮；
 * 2. 拆轮节点链路保持顺序；
 * 3. 主理人对阿倾一律称“你”，不再出现“您”的漂移。
 */
const BANNED_PHRASES = [
  '原来不是',
  '原来不用',
  '原来他',
  '心结',
  '令尊',
  '先坐下',
  '替谁认错',
  '还会剩下什么',
  '那场雨不会',
  '那场雨从来没',
  '连同上个月那场雨',
  '像个普通人',
  '比你更错',
  '这个家没有散',
  '更用力修好自己',
  '断口需要确认',
  '柄套里夹着',
  '占用您几分钟',
  '第一笔退休金',
  '我这十五年',
  '补成结论',
  '不送去吗',
  '我就说吧',
]

// 只出现主理人与阿倾两个人的场景：主理人对阿倾应一律用“你”
const AQING_ONLY_SCENES = [
  'scene_01_arrival',
  'scene_02_inspection',
  'scene_03_investigation',
  'scene_03_investigation_a',
  'scene_04_restore',
  'scene_05_recommit',
]

describe('台词声纹回归（去 AI 味 v0.2）', () => {
  it('鲸鲸按玩家的修法回应后回到原剧情', async () => {
    const scene = await loadScene('scene_05_recommit')
    for (const [key, phrase] of [['repair_kept', '摸得到'], ['repair_fresh', '替她留着']]) {
      const start = scene.nodes.find(n => n.id === scene.id + '.' + key)
      const line = scene.nodes.find(n => n.id === start?.next)
      expect(line).toMatchObject({
        type: 'dialogue', speaker: '鲸鲸', text: expect.stringContaining(phrase),
        next: scene.id + '.aqing_reposition',
      })
    }
  })

  it('全案对白共 251 条，逐条有说话人与文本', async () => {
    let total = 0
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type !== 'dialogue') continue
        total += 1
        expect(node.speaker, node.id).toBeTruthy()
        expect(node.text.trim().length, node.id).toBeGreaterThan(0)
      }
    }
    expect(total).toBe(251)
  })

  it('阿倾台词不再使用“原来……”顿悟总结句', async () => {
    const hits: string[] = []
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type === 'dialogue' && node.speaker === '阿倾' && node.text.includes('原来')) {
          hits.push(node.id)
        }
      }
    }
    expect(hits).toEqual([])
  })

  it('黑名单论文腔、主题词与客服腔不再出现在对白里', async () => {
    const hits: string[] = []
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type !== 'dialogue') continue
        for (const phrase of BANNED_PHRASES) {
          if (node.text.includes(phrase)) hits.push(`${node.id} → ${phrase}`)
        }
      }
    }
    expect(hits).toEqual([])
  })

  it('第一场“修直”拆轮链路保持顺序', async () => {
    const scene = await loadScene('scene_01_arrival')
    const byId = new Map(scene.nodes.map((node) => [node.id, node]))
    const expected = [
      'scene_01_arrival.line_steward_repair_rain',
      'scene_01_arrival.line_aqing_both',
      'scene_01_arrival.line_steward_last_month',
      'scene_01_arrival.line_aqing_last_month',
      'scene_01_arrival.line_aqing_03',
    ]
    for (let i = 0; i < expected.length - 1; i += 1) {
      const node = byId.get(expected[i])
      expect(node?.type, expected[i]).toBe('dialogue')
      expect(node && 'next' in node ? node.next : undefined, expected[i]).toBe(expected[i + 1])
    }
  })

  it('第四场“阻止重听”拆轮链路保持顺序', async () => {
    const scene = await loadScene('scene_04_restore')
    const byId = new Map(scene.nodes.map((node) => [node.id, node]))
    const expected = [
      'scene_04_restore.truth_line_aqing_refuse_rehear',
      'scene_04_restore.truth_line_steward_why',
      'scene_04_restore.truth_line_aqing_refuse_reason',
      'scene_04_restore.truth_line_steward_push_rehear',
      'scene_04_restore.rehear_open',
    ]
    for (let i = 0; i < expected.length - 1; i += 1) {
      const node = byId.get(expected[i])
      expect(node && 'next' in node ? node.next : undefined, expected[i]).toBe(expected[i + 1])
    }
  })

  it('主理人对阿倾不再混用“您”', async () => {
    const hits: string[] = []
    for (const sceneId of AQING_ONLY_SCENES) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type === 'dialogue' && node.speaker === '主理人' && node.text.includes('您')) {
          hits.push(`${node.id} → ${node.text}`)
        }
      }
    }
    expect(hits).toEqual([])
  })

  it('阿倾对主理人：第一场用“您”，第二场起统一改“你”', async () => {
    const hits: string[] = []
    for (const sceneId of listSceneIds()) {
      if (sceneId === 'scene_01_arrival' || sceneId === 'scene_00_prologue') continue
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type === 'dialogue' && node.speaker === '阿倾' && node.text.includes('您')) {
          hits.push(`${node.id} → ${node.text}`)
        }
      }
    }
    expect(hits).toEqual([])
  })

  it('第二场“接不住”补白接在阿倾自述之后', async () => {
    const scene = await loadScene('scene_02_inspection')
    const byId = new Map(scene.nodes.map((node) => [node.id, node]))
    const a = byId.get('scene_02_inspection.line_aqing_confession')
    const b = byId.get('scene_02_inspection.line_steward_reach')
    expect(a && 'next' in a ? a.next : undefined).toBe('scene_02_inspection.line_steward_reach')
    expect(b?.type).toBe('dialogue')
    expect(b && 'next' in b ? b.next : undefined).toBe('scene_02_inspection.stage_aqing_smile')
  })

  it('C 线两处口述拆轮链路保持顺序', async () => {
    const scene = await loadScene('scene_03_investigation_c')
    const byId = new Map(scene.nodes.map((node) => [node.id, node]))
    const chains = [
      [
        'scene_03_investigation_c.c2_line_steward_01',
        'scene_03_investigation_c.c2_line_xiaoman_01',
        'scene_03_investigation_c.c2_line_steward_02',
        'scene_03_investigation_c.c2_line_xiaoman_01b',
        'scene_03_investigation_c.c2_stage_emphasis',
      ],
      [
        'scene_03_investigation_c.sfx_phone_memory',
        'scene_03_investigation_c.c3_line_xiaoman_04',
        'scene_03_investigation_c.c3_line_steward_04',
        'scene_03_investigation_c.c3_line_xiaoman_04b',
        'scene_03_investigation_c.clue_c2',
        'scene_03_investigation_c.c3_line_steward_02',
      ],
    ]
    for (const chain of chains) {
      for (let i = 0; i < chain.length - 1; i += 1) {
        const node = byId.get(chain[i])
        expect(node && 'next' in node ? node.next : undefined, chain[i]).toBe(chain[i + 1])
      }
    }
  })

  it('站务员证词拆成两轮问答，与线索结算顺序一致', async () => {
    const scene = await loadScene('scene_04_restore')
    const byId = new Map(scene.nodes.map((node) => [node.id, node]))
    const chain = [
      'scene_04_restore.contradiction_3_line_staff',
      'scene_04_restore.contradiction_3_line_steward_ask',
      'scene_04_restore.contradiction_3_line_staff_02',
      'scene_04_restore.contradiction_3_line_steward',
      'scene_04_restore.contradictions_hub',
    ]
    for (let i = 0; i < chain.length - 1; i += 1) {
      const node = byId.get(chain[i])
      expect(node && 'next' in node ? node.next : undefined, chain[i]).toBe(chain[i + 1])
    }
  })

  it('结局页引语与场景新台词一致', async () => {
    const ending04 = await import('@content/endings/ending_04.json')
    const ending01 = await import('@content/endings/ending_01.json')
    const text04 = ending04.default.text.join('')
    expect(text04).toContain('你真的……不送我去吗？只要我站到他们中间，就还能像从前一样。')
    expect(text04).toContain('委托上写的是修伞，我修好了。见不见面、开不开口，那是他们自己的事，我替不了。')
    expect(text04).not.toContain('委托写的是‘修好’')
    const unknowing = ending01.default.variants.unknowing.text.join('')
    expect(unknowing).toContain('你看，她看到我，还是会笑的。这次……接到了。')
    expect(unknowing).not.toContain('我就说吧')
  })
})
