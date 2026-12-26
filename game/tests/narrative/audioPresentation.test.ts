import { describe, expect, it } from 'vitest'
import voiceoverManifest from '@content/data/voiceover_manifest.json'
import {
  BGM_PROFILES,
  bgmTrackForScene,
  midiToFrequency,
} from '@/systems/audio/bgmSynth'
import { hasVoiceover } from '@/systems/audio/voiceoverPlayer'
import { getNodeById, listSceneIds, loadScene } from '@/systems/narrative/sceneLoader'

describe('标题、章节 BGM 与角色语音表现', () => {
  it('全部角色对白都有可播放语音，且不同角色使用不同声线配置', async () => {
    const dialogueIds: string[] = []
    for (const sceneId of listSceneIds()) {
      const scene = await loadScene(sceneId)
      for (const node of scene.nodes) {
        if (node.type === 'dialogue') {
          dialogueIds.push(node.id)
        }
      }
    }

    expect(dialogueIds).toHaveLength(251)
    for (const nodeId of dialogueIds) {
      expect(hasVoiceover(nodeId), nodeId).toBe(true)
    }
    expect(Object.keys(voiceoverManifest.voices).sort()).toEqual(dialogueIds.sort())

    const profileSignatures = new Set(
      Object.values(voiceoverManifest.profiles).map(
        (profile) => `${profile.voice}|${profile.rate}|${profile.pitch}`,
      ),
    )
    expect(profileSignatures.size).toBeGreaterThanOrEqual(7)
    expect(voiceoverManifest.profiles['老挂钟'].rate).not.toBe(
      voiceoverManifest.profiles['阿倾'].rate,
    )
  })

  it('标题、序章、调查、记忆、还原、真相和结局都有对应 BGM 氛围', () => {
    expect(Object.keys(BGM_PROFILES)).toEqual([
      'title',
      'shop',
      'warm',
      'mystery',
      'memory',
      'restore',
      'truth',
      'ending',
    ])
    expect(bgmTrackForScene('scene_00_prologue', 'reality', 'scene_00_prologue.open')).toBe('shop')
    expect(
      bgmTrackForScene('scene_03_investigation', 'reality', 'scene_03_investigation.hub'),
    ).toBe('mystery')
    expect(
      bgmTrackForScene('scene_04_restore', 'restore', 'scene_04_restore.restore_truth'),
    ).toBe('restore')
    expect(
      bgmTrackForScene('scene_04_restore', 'restore', 'scene_04_restore.rehear_open'),
    ).toBe('truth')
    expect(midiToFrequency(69)).toBe(440)
    for (const profile of Object.values(BGM_PROFILES)) {
      expect(profile.bpm).toBeGreaterThanOrEqual(50)
      expect(profile.bars.length).toBeGreaterThanOrEqual(4)
      expect(profile.bars.every((bar) => bar.chord.length >= 4)).toBe(true)
    }
  })

  it('序章以旧物引入，先听见伞再看见阿倾', async () => {
    const prologue = await loadScene('scene_00_prologue')
    const entry = getNodeById(prologue, prologue.entry)
    expect(entry?.type).toBe('narration')
    if (entry?.type === 'narration') {
      expect(entry.variant).toBe('stage')
      expect(entry.vignette).toBe('dark')
      expect(entry.text).toContain('舍不得')
    }
    const arrival = await loadScene('scene_01_arrival')
    const beats = []
    let node = getNodeById(arrival, arrival.entry)
    while (node && beats.length < 25) {
      beats.push(node)
      if (!node.next) break
      node = getNodeById(arrival, node.next)
    }
    expect(beats.filter(n => n.vignette).map(n => n.vignette)).toEqual([
      'threshold', 'umbrella', 'umbrella', 'umbrella', 'shadow', 'shape', 'case',
    ])
    expect(beats.filter(n => n.type === 'dialogue' && n.speaker === '阿倾')
      .slice(0, 3).map(n => n.type === 'dialogue' && (n.displayName ?? n.speaker)))
      .toEqual(['门槛下的声音', '湿透的少年', '阿倾'])
  })
})
