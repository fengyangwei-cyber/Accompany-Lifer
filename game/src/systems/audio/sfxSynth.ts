/**
 * 关键音效合成器（占位音频包）：全部由 Web Audio 振荡器与噪声实时合成，
 * 零外部素材、零版权风险（03 音频设计明确禁用真实车站广播录音）。
 * 属「占位音频包」品质，后续可无损替换为正式授权采样。
 *
 * 所有函数只做合成，不持有状态；调度统一使用 AudioContext.currentTime，
 * 连播通过 when 参数精确对齐，不依赖 setTimeout。
 */

export type SfxKey =
  | 'rain_burst'
  | 'door_knock'
  | 'clock_tick'
  | 'body_fall'
  | 'bone_break'
  | 'luggage_away'
  | 'return_steps'
  | 'konbini_bell'
  | 'whistle'
  | 'motion_light'
  | 'cicada'
  | 'tool_taps'
  | 'phone_alert'
  | 'phone_dial'
  | 'broadcast_chime'
  | 'tv_murmur'
  | 'bell_soft'
  | 'door_creak'
  | 'memory_shimmer'
  | 'memory_rewind'

export const SFX_KEYS: readonly SfxKey[] = [
  'rain_burst',
  'door_knock',
  'clock_tick',
  'body_fall',
  'bone_break',
  'luggage_away',
  'return_steps',
  'konbini_bell',
  'whistle',
  'motion_light',
  'cicada',
  'tool_taps',
  'phone_alert',
  'phone_dial',
  'broadcast_chime',
  'tv_murmur',
  'bell_soft',
  'door_creak',
  'memory_shimmer',
  'memory_rewind',
]

/** 南站还原板声音卡 -> 音效（sound_rain 用一次性中雨脉冲，独立于循环环境雨） */
export const SOUND_CARD_SFX: Record<string, SfxKey> = {
  sound_rain: 'rain_burst',
  sound_broadcast: 'broadcast_chime',
  sound_fall: 'body_fall',
  sound_bone_break: 'bone_break',
  sound_luggage_away: 'luggage_away',
  sound_return_steps: 'return_steps',
  sound_konbini_bell: 'konbini_bell',
  sound_whistle: 'whistle',
}

/** 场景 audio 节点 cue -> 音效序列（连播间隔由播放器控制；空数组表示由环境调度特判处理） */
export const AUDIO_CUE_SFX: Record<string, readonly SfxKey[]> = {
  amb_rain_clock_nine: ['clock_tick'],
  amb_rain_swell_clock_1845: ['clock_tick'],
  sfx_aqing_memory_playback: ['memory_shimmer'],
  sfx_door_hinge_rain_in: ['door_creak'],
  sfx_env_suction_rain_broadcast: [],
  sfx_fall_umbrella_break_luggage: ['body_fall', 'bone_break', 'luggage_away'],
  sfx_hallway_light_metal: ['motion_light', 'tool_taps'],
  sfx_memory_fade_out: ['memory_shimmer'],
  sfx_memory_rain_bell: ['bell_soft', 'cicada'],
  sfx_memory_rewind: ['memory_rewind'],
  sfx_next_day_rain_bell: ['bell_soft'],
  sfx_phone_dial_connect: ['phone_dial'],
  sfx_phone_memory_rain_broadcast: ['broadcast_chime'],
  sfx_phone_message_alert: ['phone_alert'],
  sfx_truth_rain_broadcast: ['broadcast_chime'],
  sfx_tv_news_volume: ['tv_murmur'],
}

type Synth = (audio: AudioContext, dest: AudioNode, when: number) => void

function noiseBuffer(audio: AudioContext, seconds: number): AudioBuffer {
  const length = Math.max(1, Math.floor(audio.sampleRate * seconds))
  const buffer = audio.createBuffer(1, length, audio.sampleRate)
  const data = buffer.getChannelData(0)
  for (let i = 0; i < length; i += 1) {
    data[i] = Math.random() * 2 - 1
  }
  return buffer
}

/** 线性包络：points 为 [相对 when 的秒偏移, 目标值] */
function envelope(gain: GainNode, when: number, points: Array<[number, number]>) {
  gain.gain.setValueAtTime(points[0][1], when + points[0][0])
  for (let i = 1; i < points.length; i += 1) {
    gain.gain.linearRampToValueAtTime(points[i][1], when + points[i][0])
  }
}

function burst(
  audio: AudioContext,
  dest: AudioNode,
  when: number,
  options: {
    seconds: number
    type: BiquadFilterType
    frequency: number
    q?: number
    points: Array<[number, number]>
  },
) {
  const source = audio.createBufferSource()
  source.buffer = noiseBuffer(audio, options.seconds)
  const filter = audio.createBiquadFilter()
  filter.type = options.type
  filter.frequency.value = options.frequency
  if (options.q !== undefined) {
    filter.Q.value = options.q
  }
  const gain = audio.createGain()
  envelope(gain, when, options.points)
  source.connect(filter)
  filter.connect(gain)
  gain.connect(dest)
  source.start(when)
  source.stop(when + options.seconds)
}

function tone(
  audio: AudioContext,
  dest: AudioNode,
  when: number,
  options: {
    seconds: number
    type?: OscillatorType
    frequency: number
    endFrequency?: number
    points: Array<[number, number]>
  },
) {
  const oscillator = audio.createOscillator()
  oscillator.type = options.type ?? 'sine'
  oscillator.frequency.setValueAtTime(options.frequency, when)
  if (options.endFrequency !== undefined) {
    oscillator.frequency.linearRampToValueAtTime(options.endFrequency, when + options.seconds)
  }
  const gain = audio.createGain()
  envelope(gain, when, options.points)
  oscillator.connect(gain)
  gain.connect(dest)
  oscillator.start(when)
  oscillator.stop(when + options.seconds)
}

const SYNTHS: Record<SfxKey, Synth> = {
  /** 中雨脉冲：一段低通白噪声，模拟雨幕铺开（还原板 sound_rain 试听用） */
  rain_burst(audio, dest, when) {
    burst(audio, dest, when, {
      seconds: 1.8,
      type: 'lowpass',
      frequency: 900,
      points: [
        [0, 0.0001],
        [0.25, 0.32],
        [1.4, 0.28],
        [1.8, 0.0001],
      ],
    })
  },

  door_knock(audio, dest, when) {
    for (const delay of [0, 0.42, 1.02]) {
      burst(audio, dest, when + delay, {
        seconds: 0.16, type: 'bandpass', frequency: 390, q: 4,
        points: [[0, 0.5], [0.04, 0.16], [0.16, 0.0001]],
      })
    }
  },
  /** 挂钟：tick-tock 交替木感短音 */
  clock_tick(audio, dest, when) {
    for (let i = 0; i < 4; i += 1) {
      const at = when + i * 0.9
      burst(audio, dest, at, {
        seconds: 0.07,
        type: 'bandpass',
        frequency: i % 2 === 0 ? 1900 : 1400,
        q: 6,
        points: [
          [0, 0.16],
          [0.07, 0.0001],
        ],
      })
    }
  },

  /** 倒地闷响：低频扫频坠落 + 闷噪声 */
  body_fall(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.3,
      frequency: 95,
      endFrequency: 34,
      points: [
        [0, 0.6],
        [0.3, 0.0001],
      ],
    })
    burst(audio, dest, when + 0.04, {
      seconds: 0.22,
      type: 'lowpass',
      frequency: 260,
      points: [
        [0, 0.42],
        [0.22, 0.0001],
      ],
    })
  },

  /** 骨折脆响：两声高频金属爆点（清晰但不过度恐怖） */
  bone_break(audio, dest, when) {
    burst(audio, dest, when, {
      seconds: 0.05,
      type: 'bandpass',
      frequency: 3100,
      q: 3.5,
      points: [
        [0, 0.72],
        [0.05, 0.0001],
      ],
    })
    burst(audio, dest, when + 0.075, {
      seconds: 0.09,
      type: 'bandpass',
      frequency: 2400,
      q: 3,
      points: [
        [0, 0.55],
        [0.09, 0.0001],
      ],
    })
    tone(audio, dest, when + 0.02, {
      seconds: 0.14,
      frequency: 210,
      points: [
        [0, 0.3],
        [0.14, 0.0001],
      ],
    })
  },

  /** 行李箱滚轮远去：规律脉冲，音量与亮度同步衰减 */
  luggage_away(audio, dest, when) {
    for (let i = 0; i < 7; i += 1) {
      const at = when + i * 0.24
      const level = Math.max(0.02, 0.4 * Math.exp(-i * 0.55))
      burst(audio, dest, at, {
        seconds: 0.1,
        type: 'bandpass',
        frequency: 480,
        q: 1.6,
        points: [
          [0, level],
          [0.1, 0.0001],
        ],
      })
    }
  },

  /** 折返脚步：急促脚步由远及近（音量渐强、低通渐开） */
  return_steps(audio, dest, when) {
    for (let i = 0; i < 8; i += 1) {
      const at = when + i * (0.26 - i * 0.012)
      const level = 0.05 + i * 0.07
      burst(audio, dest, at, {
        seconds: 0.09,
        type: 'lowpass',
        frequency: 500 + i * 130,
        points: [
          [0, level],
          [0.09, 0.0001],
        ],
      })
    }
  },

  /** 便利店门铃：电子双音 chime + 塑料袋窸窣 */
  konbini_bell(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.5,
      frequency: 659,
      points: [
        [0, 0.4],
        [0.5, 0.0001],
      ],
    })
    tone(audio, dest, when + 0.18, {
      seconds: 0.6,
      frequency: 554,
      points: [
        [0, 0.36],
        [0.6, 0.0001],
      ],
    })
    burst(audio, dest, when + 0.5, {
      seconds: 0.55,
      type: 'highpass',
      frequency: 4200,
      points: [
        [0, 0.07],
        [0.55, 0.0001],
      ],
    })
  },

  /** 站务员哨声：两短一长高频颤音 */
  whistle(audio, dest, when) {
    const segments: Array<[number, number]> = [
      [0, 0.13],
      [0.2, 0.13],
      [0.4, 0.42],
    ]
    for (const [offset, seconds] of segments) {
      const at = when + offset
      const oscillator = audio.createOscillator()
      oscillator.type = 'sine'
      oscillator.frequency.value = 2250
      const vibrato = audio.createOscillator()
      vibrato.frequency.value = 6.5
      const vibratoGain = audio.createGain()
      vibratoGain.gain.value = 38
      vibrato.connect(vibratoGain)
      vibratoGain.connect(oscillator.frequency)
      const gain = audio.createGain()
      envelope(gain, at, [
        [0, 0.0001],
        [0.02, 0.3],
        [seconds - 0.03, 0.26],
        [seconds, 0.0001],
      ])
      oscillator.connect(gain)
      gain.connect(dest)
      oscillator.start(at)
      oscillator.stop(at + seconds)
      vibrato.start(at)
      vibrato.stop(at + seconds)
    }
  },

  /** 声控灯：跺脚闷响 -> 短暂静默 -> 电流嗡鸣亮起 */
  motion_light(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.16,
      frequency: 82,
      points: [
        [0, 0.5],
        [0.16, 0.0001],
      ],
    })
    tone(audio, dest, when + 0.55, {
      seconds: 0.9,
      type: 'sawtooth',
      frequency: 100,
      points: [
        [0, 0.0001],
        [0.1, 0.05],
        [0.75, 0.04],
        [0.9, 0.0001],
      ],
    })
    burst(audio, dest, when + 0.55, {
      seconds: 0.9,
      type: 'highpass',
      frequency: 5200,
      points: [
        [0, 0.0001],
        [0.1, 0.03],
        [0.75, 0.025],
        [0.9, 0.0001],
      ],
    })
  },

  /** 蝉鸣：高频载波脉冲群（与雨夜形成对比的记忆层声音） */
  cicada(audio, dest, when) {
    for (const offset of [0, 1.1]) {
      const at = when + offset
      const oscillator = audio.createOscillator()
      oscillator.type = 'sine'
      oscillator.frequency.value = 4800
      const tremolo = audio.createOscillator()
      tremolo.type = 'square'
      tremolo.frequency.value = 26
      const tremoloGain = audio.createGain()
      tremoloGain.gain.value = 0.5
      const gain = audio.createGain()
      envelope(gain, at, [
        [0, 0.0001],
        [0.15, 0.08],
        [0.8, 0.07],
        [1.0, 0.0001],
      ])
      tremolo.connect(tremoloGain)
      tremoloGain.connect(gain.gain)
      oscillator.connect(gain)
      gain.connect(dest)
      oscillator.start(at)
      oscillator.stop(at + 1.0)
      tremolo.start(at)
      tremolo.stop(at + 1.0)
    }
  },

  /** 工具敲击：七连击金属共振（七次修伞的反复练习） */
  tool_taps(audio, dest, when) {
    for (let i = 0; i < 7; i += 1) {
      const at = when + i * 0.3
      burst(audio, dest, at, {
        seconds: 0.12,
        type: 'bandpass',
        frequency: 2500,
        q: 8,
        points: [
          [0, 0.3],
          [0.12, 0.0001],
        ],
      })
      tone(audio, dest, at, {
        seconds: 0.1,
        frequency: 1750,
        points: [
          [0, 0.12],
          [0.1, 0.0001],
        ],
      })
    }
  },

  /** 手机提示音：两音上行 */
  phone_alert(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.1,
      frequency: 880,
      points: [
        [0, 0.34],
        [0.1, 0.0001],
      ],
    })
    tone(audio, dest, when + 0.13, {
      seconds: 0.22,
      frequency: 1109,
      points: [
        [0, 0.34],
        [0.22, 0.0001],
      ],
    })
  },

  /** 电话拨通：老式拨号音 + 接通咔哒 */
  phone_dial(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.45,
      frequency: 440,
      points: [
        [0, 0.14],
        [0.45, 0.0001],
      ],
    })
    tone(audio, dest, when, {
      seconds: 0.45,
      frequency: 480,
      points: [
        [0, 0.14],
        [0.45, 0.0001],
      ],
    })
    burst(audio, dest, when + 0.55, {
      seconds: 0.05,
      type: 'bandpass',
      frequency: 1500,
      q: 2,
      points: [
        [0, 0.3],
        [0.05, 0.0001],
      ],
    })
  },

  /** 广播提示（合成规避真实录音）：三音下行提示 + 模糊人声噪声 */
  broadcast_chime(audio, dest, when) {
    const notes = [784, 659, 523]
    notes.forEach((frequency, index) => {
      tone(audio, dest, when + index * 0.16, {
        seconds: 0.3,
        frequency,
        points: [
          [0, 0.22],
          [0.3, 0.0001],
        ],
      })
    })
    burst(audio, dest, when + 0.62, {
      seconds: 1.1,
      type: 'bandpass',
      frequency: 900,
      q: 0.8,
      points: [
        [0, 0.0001],
        [0.2, 0.075],
        [0.9, 0.06],
        [1.1, 0.0001],
      ],
    })
  },

  /** 电视新闻：模糊人声频段噪声 + 音量旋钮咔哒 */
  tv_murmur(audio, dest, when) {
    burst(audio, dest, when + 0.1, {
      seconds: 1.2,
      type: 'bandpass',
      frequency: 1200,
      q: 0.7,
      points: [
        [0, 0.0001],
        [0.15, 0.09],
        [0.5, 0.05],
        [0.7, 0.09],
        [1.2, 0.0001],
      ],
    })
    burst(audio, dest, when, {
      seconds: 0.04,
      type: 'bandpass',
      frequency: 2000,
      q: 3,
      points: [
        [0, 0.22],
        [0.04, 0.0001],
      ],
    })
  },

  /** 柔和门铃：单音长衰减（记忆层 / 次日晨） */
  bell_soft(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 1.3,
      frequency: 1318,
      points: [
        [0, 0.24],
        [1.3, 0.0001],
      ],
    })
    tone(audio, dest, when, {
      seconds: 0.9,
      frequency: 2637,
      points: [
        [0, 0.08],
        [0.9, 0.0001],
      ],
    })
  },

  /** 门轴吱呀 + 雨声涌入感（雨声由环境通道承担，这里只做门） */
  door_creak(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.85,
      type: 'sawtooth',
      frequency: 92,
      endFrequency: 58,
      points: [
        [0, 0.0001],
        [0.12, 0.09],
        [0.6, 0.06],
        [0.85, 0.0001],
      ],
    })
    burst(audio, dest, when + 0.05, {
      seconds: 0.7,
      type: 'bandpass',
      frequency: 800,
      q: 2.2,
      points: [
        [0, 0.05],
        [0.4, 0.08],
        [0.7, 0.0001],
      ],
    })
  },

  /** 记忆微光：高频正弦簇错落浮现（阿倾记忆回放） */
  memory_shimmer(audio, dest, when) {
    const partials = [1240, 1860, 2790]
    partials.forEach((frequency, index) => {
      const at = when + index * 0.14
      tone(audio, dest, at, {
        seconds: 1.0,
        frequency,
        points: [
          [0, 0.0001],
          [0.2, 0.1 - index * 0.02],
          [0.7, 0.06 - index * 0.015],
          [1.0, 0.0001],
        ],
      })
    })
  },

  /** 记忆倒带：快速上行扫频 + 轻噪声 */
  memory_rewind(audio, dest, when) {
    tone(audio, dest, when, {
      seconds: 0.55,
      frequency: 320,
      endFrequency: 1500,
      points: [
        [0, 0.16],
        [0.55, 0.0001],
      ],
    })
    burst(audio, dest, when, {
      seconds: 0.5,
      type: 'highpass',
      frequency: 3000,
      points: [
        [0, 0.04],
        [0.5, 0.0001],
      ],
    })
  },
}

export function playSfxKey(audio: AudioContext, dest: AudioNode, key: SfxKey, when?: number) {
  SYNTHS[key](audio, dest, when ?? audio.currentTime)
}

/** 连播一列音效；gap 为相邻音效起始间隔（长音效自然交叠，符合叙事连播感） */
export function playSfxSequence(
  audio: AudioContext,
  dest: AudioNode,
  keys: readonly SfxKey[],
  gap = 0.7,
) {
  const start = audio.currentTime + 0.03
  keys.forEach((key, index) => {
    playSfxKey(audio, dest, key, start + index * gap)
  })
}
