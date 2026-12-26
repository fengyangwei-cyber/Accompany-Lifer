import { describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import fs from 'node:fs'
import path from 'node:path'
import { AUDIO_CUE_SFX, SFX_KEYS, SOUND_CARD_SFX } from '@/systems/audio/sfxSynth'
import { getRestorePuzzle } from '@/systems/content/restoreCatalog'
import { listSceneIds, loadScene } from '@/systems/narrative/sceneLoader'
import { useAudioStore } from '@/stores/audio'

/**
 * G-02 音效映射完整性：
 * 场景 audio 节点与还原板声音卡都必须有合成音效映射，
 * 防止后续新增内容时漏配（「声音是证据的一部分」依赖逐条音频）。
 */

async function collectSceneCueIds(): Promise<string[]> {
  const cueIds = new Set<string>()
  for (const sceneId of listSceneIds()) {
    const scene = await loadScene(sceneId)
    for (const node of scene.nodes) {
      if (node.type === 'audio') {
        cueIds.add(node.cue)
      }
    }
  }
  return [...cueIds]
}

describe('音效映射完整性（G-02）', () => {
  it('合成音效注册表无重复键', () => {
    expect(new Set(SFX_KEYS).size).toBe(SFX_KEYS.length)
    expect(SFX_KEYS.length).toBe(20)
  })

  it('南站还原板全部声音卡都有音效映射', () => {
    const puzzle = getRestorePuzzle('south_station')
    for (const card of puzzle.sound_cards) {
      expect(SOUND_CARD_SFX[card.id], `声音卡缺少映射：${card.id}`).toBeDefined()
    }
    expect(Object.keys(SOUND_CARD_SFX).length).toBe(puzzle.sound_cards.length)
  })

  it('全部场景 audio cue 都有音效映射', async () => {
    const cueIds = await collectSceneCueIds()
    expect(cueIds.length).toBeGreaterThan(0)
    for (const cueId of cueIds) {
      expect(AUDIO_CUE_SFX[cueId], `audio cue 缺少映射：${cueId}`).toBeDefined()
    }
  })

  it('映射引用的音效键全部已注册', () => {
    const registered = new Set<string>(SFX_KEYS)
    for (const [cardId, key] of Object.entries(SOUND_CARD_SFX)) {
      expect(registered.has(key), `声音卡 ${cardId} 引用未注册音效：${key}`).toBe(true)
    }
    for (const [cueId, keys] of Object.entries(AUDIO_CUE_SFX)) {
      for (const key of keys) {
        expect(registered.has(key), `cue ${cueId} 引用未注册音效：${key}`).toBe(true)
      }
    }
  })

  it('设计文档 03 关键音效清单的十项全部有合成实现', () => {
    // 03_音频与演出设计.md 第 3 节清单：骨折、倒地、行李箱、折返脚步、
    // 便利店门铃、站务员哨声、声控灯电流、蝉鸣、工具敲击、手机提示音
    const required: string[] = [
      'bone_break',
      'body_fall',
      'luggage_away',
      'return_steps',
      'konbini_bell',
      'whistle',
      'motion_light',
      'cicada',
      'tool_taps',
      'phone_alert',
    ]
    const registered = new Set<string>(SFX_KEYS)
    for (const key of required) {
      expect(registered.has(key), `设计清单音效未实现：${key}`).toBe(true)
    }
  })
})

describe('audio store 无 AudioContext 时安全降级', () => {
  it('合成播放方法在未启动音频引擎时不抛错（happy-dom 无 AudioContext）', () => {
    setActivePinia(createPinia())
    const audio = useAudioStore()
    expect(() => audio.playSfx('bone_break')).not.toThrow()
    expect(() => audio.playSoundCard('sound_bone_break')).not.toThrow()
    expect(() => audio.playSoundCardSequence(['sound_rain', 'sound_fall'])).not.toThrow()
    expect(() => audio.triggerAudioCue('sfx_fall_umbrella_break_luggage')).not.toThrow()
    expect(() => audio.triggerAudioCue('sfx_env_suction_rain_broadcast')).not.toThrow()
    expect(() => audio.triggerAudioCue('amb_rain_swell_clock_1845')).not.toThrow()
    expect(audio.started).toBe(false)
  })
})

describe('资产引用一致性', () => {
  it('代码引用的图片文件在磁盘上存在（WebP 化后无残留 PNG 引用）', () => {
    const srcDir = path.resolve(__dirname, '../../src')
    const referenced: string[] = []
    const walk = (dir: string) => {
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name)
        if (entry.isDirectory()) {
          walk(full)
        } else if (/\.(vue|ts)$/.test(entry.name)) {
          const content = fs.readFileSync(full, 'utf-8')
          for (const match of content.matchAll(/@assets\/([a-z/0-9_]+\.(?:png|webp|jpg))/g)) {
            referenced.push(match[1]!)
          }
        }
      }
    }
    walk(srcDir)
    const assetsDir = path.resolve(__dirname, '../../assets')
    expect(referenced.length).toBeGreaterThan(0)
    for (const file of referenced) {
      expect(
        fs.existsSync(path.join(assetsDir, file)),
        `代码引用的图片不存在：${file}`,
      ).toBe(true)
      expect(file.endsWith('.png'), `应使用 WebP 而非 PNG：${file}`).toBe(false)
    }
  })
})
