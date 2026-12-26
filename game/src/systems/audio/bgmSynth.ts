/**
 * 原创程序化 BGM：以柔和和弦垫与稀疏旋律构成章节氛围。
 * 不采样任何现有音乐，运行时不依赖额外网络素材；后续可平移到正式配乐文件。
 */

export type BgmTrack =
  | 'title'
  | 'shop'
  | 'warm'
  | 'mystery'
  | 'memory'
  | 'restore'
  | 'truth'
  | 'ending'

interface BgmBar {
  chord: number[]
  melody: Array<number | null>
}

interface BgmProfile {
  bpm: number
  gain: number
  padWave: OscillatorType
  bars: BgmBar[]
}

export interface BgmHandle {
  stop(): void
}

export const BGM_PROFILES: Record<BgmTrack, BgmProfile> = {
  title: {
    bpm: 54,
    gain: 0.58,
    padWave: 'sine',
    bars: [
      { chord: [50, 57, 62, 65, 69], melody: [74, null, 72, 69, null, 67, 69, null] },
      { chord: [46, 53, 58, 62, 65], melody: [70, null, 69, 65, null, 62, 65, null] },
      { chord: [41, 53, 57, 60, 65], melody: [72, null, 69, 65, null, 64, 65, null] },
      { chord: [48, 55, 60, 64, 67], melody: [67, null, 64, 62, null, 64, 67, null] },
    ],
  },
  shop: {
    bpm: 62,
    gain: 0.54,
    padWave: 'sine',
    bars: [
      { chord: [48, 55, 60, 64, 67], melody: [72, null, 67, 69, 71, null, 67, null] },
      { chord: [45, 52, 57, 60, 64], melody: [69, null, 64, 67, 69, null, 72, null] },
      { chord: [41, 48, 53, 57, 60], melody: [69, null, 67, 64, 65, null, 69, null] },
      { chord: [43, 50, 55, 59, 62], melody: [67, null, 62, 64, 67, null, 71, null] },
    ],
  },
  warm: {
    bpm: 60,
    gain: 0.52,
    padWave: 'triangle',
    bars: [
      { chord: [41, 48, 53, 57, 60], melody: [72, null, 69, 67, 65, null, 67, null] },
      { chord: [48, 55, 60, 64, 67], melody: [72, 74, null, 72, 67, null, 64, null] },
      { chord: [50, 57, 62, 65, 69], melody: [69, null, 72, 74, null, 69, 67, null] },
      { chord: [46, 53, 58, 62, 65], melody: [70, null, 69, 65, 62, null, 65, null] },
    ],
  },
  mystery: {
    bpm: 56,
    gain: 0.48,
    padWave: 'sine',
    bars: [
      { chord: [38, 45, 50, 53, 57], melody: [74, null, null, 72, 69, null, null, null] },
      { chord: [46, 53, 58, 62, 65], melody: [70, null, null, 69, 65, null, null, null] },
      { chord: [43, 50, 55, 58, 62], melody: [74, null, null, 70, 67, null, null, null] },
      { chord: [45, 52, 57, 61, 64], melody: [76, null, null, 73, 69, null, null, null] },
    ],
  },
  memory: {
    bpm: 66,
    gain: 0.46,
    padWave: 'sine',
    bars: [
      { chord: [45, 52, 57, 60, 64], melody: [81, null, 76, 79, null, 76, 72, null] },
      { chord: [41, 48, 53, 57, 60], melody: [77, null, 72, 76, null, 72, 69, null] },
      { chord: [48, 55, 60, 64, 67], melody: [79, null, 76, 72, null, 74, 76, null] },
      { chord: [43, 50, 55, 59, 62], melody: [74, null, 71, 67, null, 71, 74, null] },
    ],
  },
  restore: {
    bpm: 50,
    gain: 0.44,
    padWave: 'sine',
    bars: [
      { chord: [38, 45, 50, 53, 57], melody: [74, null, null, null, 69, null, null, null] },
      { chord: [38, 45, 50, 53, 57], melody: [null, null, 72, null, null, 65, null, null] },
      { chord: [43, 50, 55, 58, 62], melody: [74, null, null, null, 70, null, null, null] },
      { chord: [45, 52, 57, 61, 64], melody: [null, null, 73, null, null, 69, null, null] },
    ],
  },
  truth: {
    bpm: 64,
    gain: 0.55,
    padWave: 'triangle',
    bars: [
      { chord: [41, 48, 53, 57, 60], melody: [72, 74, null, 72, 69, null, 67, null] },
      { chord: [48, 55, 60, 64, 67], melody: [72, 76, null, 74, 72, null, 67, null] },
      { chord: [50, 57, 62, 65, 69], melody: [74, null, 72, 69, 65, null, 67, 69] },
      { chord: [46, 53, 58, 62, 65], melody: [70, null, 69, 65, 62, null, 65, null] },
    ],
  },
  ending: {
    bpm: 62,
    gain: 0.56,
    padWave: 'triangle',
    bars: [
      { chord: [48, 55, 60, 64, 67], melody: [72, null, 74, 76, null, 74, 72, null] },
      { chord: [43, 50, 55, 59, 62], melody: [71, null, 74, 71, null, 67, 71, null] },
      { chord: [45, 52, 57, 60, 64], melody: [72, null, 76, 72, null, 69, 72, null] },
      { chord: [41, 48, 53, 57, 60], melody: [69, null, 72, 69, null, 65, 67, null] },
    ],
  },
}

export function midiToFrequency(note: number): number {
  return 440 * 2 ** ((note - 69) / 12)
}

export function bgmTrackForScene(
  sceneId: string,
  layer: string,
  nodeId: string,
): BgmTrack {
  if (sceneId === 'scene_00_prologue') {
    return 'shop'
  }
  if (
    sceneId === 'scene_04_restore' &&
    (nodeId.includes('rehear') ||
      nodeId.includes('truth_') ||
      nodeId.includes('clue_06'))
  ) {
    return 'truth'
  }
  if (sceneId === 'scene_04_restore') {
    return 'restore'
  }
  if (layer === 'memory' || layer === 'mind') {
    return 'memory'
  }
  if (sceneId === 'scene_02_inspection' || sceneId === 'scene_03_investigation') {
    return 'mystery'
  }
  if (sceneId === 'scene_05_recommit' || sceneId === 'scene_06_intervention') {
    return 'warm'
  }
  return 'mystery'
}

export function startBgm(
  audio: AudioContext,
  destination: AudioNode,
  track: BgmTrack,
): BgmHandle {
  const profile = BGM_PROFILES[track]
  const output = audio.createGain()
  output.gain.value = profile.gain
  output.connect(destination)
  const beatSeconds = 60 / profile.bpm
  let barIndex = 0
  let nextBarAt = audio.currentTime + 0.08
  let stopped = false

  const scheduleTone = (
    note: number,
    when: number,
    duration: number,
    level: number,
    type: OscillatorType,
    attack: number,
    release: number,
  ) => {
    const oscillator = audio.createOscillator()
    oscillator.type = type
    oscillator.frequency.value = midiToFrequency(note)
    const gain = audio.createGain()
    gain.gain.setValueAtTime(0.0001, when)
    gain.gain.linearRampToValueAtTime(level, when + attack)
    gain.gain.setValueAtTime(level, Math.max(when + attack, when + duration - release))
    gain.gain.linearRampToValueAtTime(0.0001, when + duration)
    oscillator.connect(gain)
    gain.connect(output)
    oscillator.start(when)
    oscillator.stop(when + duration + 0.05)
  }

  const scheduleBar = (at: number, index: number) => {
    const bar = profile.bars[index % profile.bars.length]!
    const duration = beatSeconds * 8
    bar.chord.forEach((note, chordIndex) => {
      // 低音略厚，上方和弦音保持轻柔，避免八音盒式的单一高音。
      const level = chordIndex === 0 ? 0.052 : 0.03
      scheduleTone(note, at, duration, level, profile.padWave, 1.2, 1.8)
    })
    bar.melody.forEach((note, step) => {
      if (note === null) {
        return
      }
      scheduleTone(
        note,
        at + step * beatSeconds,
        2.6,
        0.09,
        'sine',
        0.05,
        2.2,
      )
    })
  }

  const tick = () => {
    if (stopped) {
      return
    }
    const horizon = audio.currentTime + 1.5
    while (nextBarAt < horizon) {
      scheduleBar(nextBarAt, barIndex)
      nextBarAt += beatSeconds * 8
      barIndex += 1
    }
  }

  tick()
  const timer = setInterval(tick, 450)
  return {
    stop() {
      if (stopped) {
        return
      }
      stopped = true
      clearInterval(timer)
      const now = audio.currentTime
      output.gain.cancelScheduledValues(now)
      output.gain.setValueAtTime(output.gain.value, now)
      output.gain.linearRampToValueAtTime(0.0001, now + 0.3)
      setTimeout(() => {
        try {
          output.disconnect()
        } catch {
          // 音频上下文已关闭时忽略
        }
      }, 350)
    },
  }
}
