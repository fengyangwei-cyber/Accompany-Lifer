import voiceoverManifest from '@content/data/voiceover_manifest.json'

interface VoiceoverEntry {
  file: string
  text_hash: string
  speaker: string
}

interface VoiceoverManifest {
  voices: Record<string, VoiceoverEntry>
}

const voices = (voiceoverManifest as VoiceoverManifest).voices
let currentAudio: HTMLAudioElement | null = null
let currentVolume = 0.85

function clampVolume(volume: number) {
  return Math.min(1, Math.max(0, volume))
}

export function hasVoiceover(nodeId: string): boolean {
  return Boolean(voices[nodeId])
}

export function playVoiceover(nodeId: string, volume: number): boolean {
  stopVoiceover()
  const entry = voices[nodeId]
  if (!entry || typeof Audio === 'undefined') {
    return false
  }

  currentVolume = clampVolume(volume)
  if (currentVolume <= 0) {
    return false
  }

  const audio = new Audio(
    `${import.meta.env.BASE_URL}audio/voice/${encodeURIComponent(entry.file)}?v=${entry.text_hash}`,
  )
  audio.preload = 'auto'
  audio.volume = currentVolume
  audio.addEventListener('ended', () => {
    if (currentAudio === audio) {
      currentAudio = null
    }
  })
  currentAudio = audio
  try {
    const playback = audio.play()
    if (playback) {
      void playback.catch(() => {
        if (currentAudio === audio) {
          currentAudio = null
        }
      })
    }
  } catch {
    currentAudio = null
    return false
  }
  return true
}

export function setVoiceoverVolume(volume: number) {
  currentVolume = clampVolume(volume)
  if (currentAudio) {
    currentAudio.volume = currentVolume
  }
}

export function stopVoiceover() {
  if (!currentAudio) {
    return
  }
  currentAudio.pause()
  currentAudio.currentTime = 0
  currentAudio = null
}
