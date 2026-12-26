import { defineStore } from 'pinia'
import {
  AUDIO_CUE_SFX,
  SOUND_CARD_SFX,
  playSfxSequence,
  type SfxKey,
} from '@/systems/audio/sfxSynth'
import { startBgm, type BgmHandle, type BgmTrack } from '@/systems/audio/bgmSynth'

/**
 * 音频引擎：Web Audio 三通道（music / ambient / sfx）。
 * 不依赖任何外部素材：雨声由白噪声滤波合成，
 * 关键音效由 sfxSynth 实时合成（占位音频包品质，可后续换正式采样），
 * 支撑剧本"现实层雨声贴近 / 心意层雨声变远"的双层听觉差异
 * 与"声音是证据的一部分"的还原玩法。
 *
 * AudioContext 与增益节点属于非序列化的浏览器对象，
 * 保存在模块级变量中，不进入 Pinia 响应式状态。
 */

type Bus = 'music' | 'ambient' | 'sfx'

const DEFAULT_VOLUMES: Record<Bus, number> = { music: 0.6, ambient: 0.6, sfx: 0.9 }

interface RainVoice {
  source: AudioBufferSourceNode
  filter: BiquadFilterNode
  gain: GainNode
}

const NEAR_FILTER_HZ = 1500
const FAR_FILTER_HZ = 420
const NEAR_GAIN = 0.3
const FAR_GAIN = 0.1
const RAMP_SECONDS = 0.8

let ctx: AudioContext | null = null
let masterGain: GainNode | null = null
const buses: Record<Bus, GainNode | null> = { music: null, ambient: null, sfx: null }
let rainVoice: RainVoice | null = null
let bgmHandle: BgmHandle | null = null

function createNoiseBuffer(audio: AudioContext): AudioBuffer {
  const length = audio.sampleRate * 2
  const buffer = audio.createBuffer(1, length, audio.sampleRate)
  const data = buffer.getChannelData(0)
  let last = 0
  for (let i = 0; i < length; i += 1) {
    const white = Math.random() * 2 - 1
    last = (last + 0.02 * white) / 1.02
    data[i] = last * 3.2
  }
  return buffer
}

export const useAudioStore = defineStore('audio', {
  state: () => ({
    muted: false,
    started: false,
    rainActive: false,
    rainDistant: false,
    volumes: { ...DEFAULT_VOLUMES } as Record<Bus, number>,
    bgmTrack: null as BgmTrack | null,
  }),

  actions: {
    ensureStarted() {
      if (this.started) {
        void ctx?.resume()
        return
      }
      const Ctor = window.AudioContext
      if (!Ctor) {
        return
      }
      const audio = new Ctor()
      ctx = audio
      masterGain = audio.createGain()
      masterGain.gain.value = this.muted ? 0 : 1
      masterGain.connect(audio.destination)
      buses.ambient = audio.createGain()
      buses.ambient.gain.value = this.volumes.ambient
      buses.ambient.connect(masterGain)
      buses.music = audio.createGain()
      buses.music.gain.value = this.volumes.music
      buses.music.connect(masterGain)
      buses.sfx = audio.createGain()
      buses.sfx.gain.value = this.volumes.sfx
      buses.sfx.connect(masterGain)
      if (this.bgmTrack) {
        bgmHandle = startBgm(audio, buses.music, this.bgmTrack)
      }
      this.started = true
      void audio.resume()
    },

    /** 切换原创程序化 BGM；同一曲目重复调用不会重启。 */
    setBgm(track: BgmTrack | null) {
      if (this.bgmTrack === track) {
        if (track && !bgmHandle) {
          this.ensureStarted()
        }
        return
      }
      this.bgmTrack = track
      this.ensureStarted()
      if (bgmHandle) {
        bgmHandle.stop()
        bgmHandle = null
      }
      if (track && ctx && buses.music) {
        bgmHandle = startBgm(ctx, buses.music, track)
      }
    },

    /** 设置某一总线音量（0–1），设置面板与总线实时联动 */
    setVolume(bus: Bus, volume: number) {
      const clamped = Math.min(1, Math.max(0, volume))
      this.volumes[bus] = clamped
      const audio = ctx
      const gain = buses[bus]
      if (!audio || !gain) {
        return
      }
      const now = audio.currentTime
      gain.gain.cancelScheduledValues(now)
      gain.gain.linearRampToValueAtTime(clamped, now + 0.1)
    },

    startRain() {
      this.ensureStarted()
      const audio = ctx
      if (!audio || !buses.ambient || this.rainActive) {
        return
      }
      const source = audio.createBufferSource()
      source.buffer = createNoiseBuffer(audio)
      source.loop = true
      const filter = audio.createBiquadFilter()
      filter.type = 'lowpass'
      filter.frequency.value = this.rainDistant ? FAR_FILTER_HZ : NEAR_FILTER_HZ
      const gain = audio.createGain()
      gain.gain.value = this.rainDistant ? FAR_GAIN : NEAR_GAIN
      source.connect(filter)
      filter.connect(gain)
      gain.connect(buses.ambient)
      source.start()
      rainVoice = { source, filter, gain }
      this.rainActive = true
    },

    setRainDistant(distant: boolean) {
      this.rainDistant = distant
      const audio = ctx
      if (!audio || !rainVoice) {
        return
      }
      const now = audio.currentTime
      rainVoice.filter.frequency.cancelScheduledValues(now)
      rainVoice.filter.frequency.linearRampToValueAtTime(
        distant ? FAR_FILTER_HZ : NEAR_FILTER_HZ,
        now + RAMP_SECONDS,
      )
      rainVoice.gain.gain.cancelScheduledValues(now)
      rainVoice.gain.gain.linearRampToValueAtTime(distant ? FAR_GAIN : NEAR_GAIN, now + RAMP_SECONDS)
    },

    /** 环境声骤然抽空（第二场"所有环境声骤然抽空"），seconds 后缓慢恢复 */
    duckRain(seconds: number) {
      const audio = ctx
      if (!audio || !rainVoice) {
        return
      }
      const now = audio.currentTime
      const target = this.rainDistant ? FAR_GAIN : NEAR_GAIN
      rainVoice.gain.gain.cancelScheduledValues(now)
      rainVoice.gain.gain.setValueAtTime(rainVoice.gain.gain.value, now)
      rainVoice.gain.gain.linearRampToValueAtTime(0.0001, now + 0.12)
      rainVoice.gain.gain.setValueAtTime(0.0001, now + seconds)
      rainVoice.gain.gain.linearRampToValueAtTime(target, now + seconds + 1.2)
    },

    /** 雨声渐强（第一场 18:45 等待时刻），seconds 后回到原位 */
    swellRain(seconds: number) {
      const audio = ctx
      if (!audio || !rainVoice) {
        return
      }
      const now = audio.currentTime
      const base = this.rainDistant ? FAR_GAIN : NEAR_GAIN
      rainVoice.gain.gain.cancelScheduledValues(now)
      rainVoice.gain.gain.setValueAtTime(rainVoice.gain.gain.value, now)
      rainVoice.gain.gain.linearRampToValueAtTime(Math.min(0.5, base * 2), now + 1.2)
      rainVoice.gain.gain.setValueAtTime(Math.min(0.5, base * 2), now + seconds)
      rainVoice.gain.gain.linearRampToValueAtTime(base, now + seconds + 1.5)
    },

    /** 播放一个合成音效 */
    playSfx(key: SfxKey) {
      this.ensureStarted()
      const audio = ctx
      if (!audio || !buses.sfx) {
        return
      }
      playSfxSequence(audio, buses.sfx, [key], 0)
    },

    /** 南站还原板声音卡试听：点卡即听对应音效 */
    playSoundCard(cardId: string) {
      const key = SOUND_CARD_SFX[cardId]
      if (!key) {
        return
      }
      this.playSfx(key)
    },

    /** 「播放这段记忆」：按已排入的顺序连播声音卡 */
    playSoundCardSequence(cardIds: readonly string[]) {
      const keys = cardIds
        .map((cardId) => SOUND_CARD_SFX[cardId])
        .filter((key): key is SfxKey => Boolean(key))
      if (keys.length === 0) {
        return
      }
      this.ensureStarted()
      const audio = ctx
      if (!audio || !buses.sfx) {
        return
      }
      playSfxSequence(audio, buses.sfx, keys, 0.9)
    },

    /**
     * 场景 audio 节点触发：按 cue 映射连播合成音效；
     * 环境抽空/雨声渐强属循环环境声的调度，单独特判。
     */
    triggerAudioCue(cueId: string) {
      if (cueId === 'sfx_env_suction_rain_broadcast') {
        this.duckRain(1.6)
        return
      }
      if (cueId === 'amb_rain_swell_clock_1845') {
        this.swellRain(2.2)
      }
      const keys = AUDIO_CUE_SFX[cueId]
      if (!keys || keys.length === 0) {
        return
      }
      this.ensureStarted()
      const audio = ctx
      if (!audio || !buses.sfx) {
        return
      }
      playSfxSequence(audio, buses.sfx, keys, 0.8)
    },

    setMuted(muted: boolean) {
      this.muted = muted
      const audio = ctx
      if (!audio || !masterGain) {
        return
      }
      const now = audio.currentTime
      masterGain.gain.cancelScheduledValues(now)
      masterGain.gain.linearRampToValueAtTime(muted ? 0 : 1, now + 0.2)
    },

    stopAll() {
      if (rainVoice) {
        try {
          rainVoice.source.stop()
        } catch {
          // 已停止则忽略
        }
        rainVoice = null
      }
      this.rainActive = false
      bgmHandle?.stop()
      bgmHandle = null
      void ctx?.close().catch(() => undefined)
      ctx = null
      masterGain = null
      buses.ambient = null
      buses.music = null
      buses.sfx = null
      this.started = false
    },
  },
})
