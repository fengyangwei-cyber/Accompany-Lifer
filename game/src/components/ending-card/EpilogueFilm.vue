<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { useAudioStore } from '@/stores/audio'
import { useSettingsStore } from '@/stores/settings'
import { epilogueFor, farewell } from '@/systems/endings/epilogue'
import type { EndingResolution } from '@/systems/endings/endingResolver'
import present from '@assets/images/epilogue.webp'
import past from '@assets/images/memory.webp'

const props = defineProps<{ result: EndingResolution; title: string; preview?: boolean }>()
defineEmits<{ record: [] }>()
const audio = useAudioStore()
const settings = useSettingsStore()
const cuts = computed(() => epilogueFor(props.result))
const index = ref(0)
const shot = computed(() => cuts.value[Math.min(index.value, cuts.value.length - 1)]!)
const done = computed(() => index.value >= cuts.value.length)
const waiting = ref(false)
const paused = ref(false)
const soundOff = ref(settings.muted)
const positions: Record<string, [string, number, number]> = {
  station: [present, 0, 0], blanket: [present, 1, 0], together: [present, 0, 1], window: [present, 1, 1],
  school: [past, 0, 0], sleeve: [past, 1, 0], soup: [past, 0, 1], smile: [past, 1, 1],
}
const picture = computed(() => {
  const [src, x, y] = positions[shot.value.art]!
  return { backgroundImage: 'url("' + src + '")', backgroundPosition: (x ? '99.6%' : '.4%') + ' ' + (y ? '99.6%' : '.4%') }
})
const indoors = computed(() => ['blanket','soup','window'].includes(shot.value.art))
const cleared = computed(() => ['together', 'smile'].includes(shot.value.art) || done.value)
const assets = import.meta.env.BASE_URL + 'audio/epilogue/'
let song: HTMLAudioElement | undefined
let line: HTMLAudioElement | undefined
let fading: HTMLAudioElement | undefined
let fade = 1
let elapsed = 0
let clock = 0
let interval: number
let answered = false
const resume = (track?: HTMLAudioElement) => {
  if (!track || track.ended || paused.value) return
  void track.play()?.catch(() => { /* 自动播放受限时，下一次手势恢复。 */ })
}
function mix() {
  const level = soundOff.value ? 0 : settings.musicVolume
  if (song) song.volume = level * fade * (done.value ? .43 : .85)
  if (fading) fading.volume = level * (1 - fade) * .85
  if (line) line.volume = soundOff.value || !settings.voiceEnabled ? 0 : settings.voiceVolume
}
function music(name: string) {
  fading?.pause()
  fading = song
  fade = 0
  song = new Audio(assets + name + '.mp3')
  song.loop = true
  mix()
  resume(song)
}
function show() {
  waiting.value = false
  elapsed = 0
  clock = performance.now()
  line?.pause()
  line = undefined
  if (!done.value && shot.value.speaker && settings.voiceEnabled) {
    line = new Audio(assets + shot.value.id + '.mp3')
    line.preload = 'auto'
  }
  if (cleared.value) audio.duckRain(60)
  if (!done.value && shot.value.id === 'wait') audio.playSfx('whistle')
  if (!done.value && shot.value.id === 'waiting') audio.playSfx('clock_tick')
  mix()
}
function advance() {
  if (done.value || paused.value) return
  if (shot.value.action && !waiting.value) {
    waiting.value = true
    return
  }
  if (shot.value.action && !answered) {
    answered = true
    music(props.result.ending_id === 'ending_03' ? 'answer' : 'afterglow')
  }
  index.value++
  show()
}
function tick() {
  const now = performance.now()
  const dt = Math.min(250, now - clock)
  clock = now
  if (paused.value) return
  if (fade < 1) {
    fade = Math.min(1, fade + dt / 1600)
    mix()
    if (fade === 1) { fading?.pause(); fading = undefined }
  }
  if (done.value) return
  const before = elapsed
  elapsed += dt
  if (before < 620 && elapsed >= 620) resume(line)
  if (waiting.value || elapsed < shot.value.seconds * 1000) return
  if (line && !line.paused && !line.ended && elapsed < 10000) return
  if (shot.value.action) waiting.value = true
  else advance()
}
function pause() {
  paused.value = !paused.value
  audio.setMuted(paused.value || soundOff.value)
  if (paused.value) { song?.pause(); fading?.pause(); line?.pause() }
  else { resume(song); resume(fading); if (elapsed >= 620) resume(line) }
}
function replay() {
  index.value = 0
  answered = false
  paused.value = false
  audio.setRainDistant(true)
  music('question')
  show()
}
function skip() {
  paused.value = false
  audio.setMuted(soundOff.value)
  index.value = cuts.value.length
  show()
  resume(song)
}
function onKey(e: KeyboardEvent) {
  if (e.repeat || e.altKey || e.ctrlKey || e.metaKey || done.value) return
  if (e.target instanceof Element && e.target.closest('a,button')) return
  if (e.key === ' ') { e.preventDefault(); pause() }
  if (e.key === 'Enter' || e.key === 'ArrowRight') { e.preventDefault(); advance() }
}
function onVisibility() {
  if (document.hidden && !paused.value && !done.value) pause()
}
function toggleSound() {
  soundOff.value = !soundOff.value
  audio.setMuted(soundOff.value || paused.value)
  mix()
  if (!soundOff.value) resume(song)
}
function unlock() {
  audio.ensureStarted()
  if (song?.paused) resume(song)
}
watch(() => [settings.musicVolume, settings.voiceVolume, settings.voiceEnabled], mix)
onMounted(() => {
  audio.setBgm(null)
  audio.setRainDistant(true)
  audio.startRain()
  music('question')
  show()
  interval = window.setInterval(tick, 50)
  document.addEventListener('keydown', onKey)
  document.addEventListener('visibilitychange', onVisibility)
})
onBeforeUnmount(() => {
  window.clearInterval(interval)
  document.removeEventListener('keydown', onKey)
  document.removeEventListener('visibilitychange', onVisibility)
  for (const track of [song, fading, line]) track?.pause()
  audio.setMuted(settings.muted)
  audio.setRainDistant(false)
})
</script>

<template>
  <section class="film" :class="{ paused, done }" aria-label="偏向你的伞 · 尾声" @pointerdown="unlock">
    <div class="frame">
      <Transition name="dissolve">
        <div :key="shot.art" class="still" :style="picture"></div>
      </Transition>
      <div v-if="!cleared && !indoors" class="rain" aria-hidden="true">
        <i v-for="n in 76" :key="n" :style="{ left: (n * 37 % 101) + '%', animationDelay: -(n * 1.73 % 2) + 's', animationDuration: (.64 + n % 7 * .1) + 's' }"></i>
      </div>
      <div v-if="shot.art === 'soup'" class="steam" aria-hidden="true"><i/><i/><i/></div>
      <div class="shade"></div>
    </div>
    <nav class="tools" aria-label="放映控制">
      <button v-if="!done" @click="pause">{{ paused ? '继续' : '暂停' }}</button>
      <button @click="toggleSound">{{ soundOff ? '开启声音' : '静音' }}</button>
      <button v-if="!done" class="skip" @click="skip">跳过</button>
    </nav>
    <template v-if="!done">
      <div class="cinema" @click="paused ? pause() : advance()">
        <div class="caption" :key="index" aria-live="polite">
          <span v-if="shot.speaker" class="speaker">{{ shot.speaker }}</span>
          <p class="line">{{ shot.text }}</p>
        </div>
      </div>
      <button v-if="paused" class="resume" @click="pause">继续听</button>
      <button v-else-if="waiting" class="action" @click="advance">{{ shot.action }}</button>
      <button v-else class="next" aria-label="下一幕" @click="advance">›</button>
    </template>
    <section v-else class="farewell">
      <h1>{{ title.replace(/^.*《|》$/g, '') }}</h1>
      <div class="message"><span class="jingjing-badge"></span>鲸鲸</div>
      <p class="line">{{ farewell[result.ending_id] }}</p>
      <div class="links">
        <button @click="replay">再看一遍</button>
        <button class="record" @click="$emit('record')">{{ preview ? '返回试映厅' : '翻开委托簿' }}</button>
        <RouterLink v-if="!preview" to="/">打烊回家</RouterLink>
      </div>
    </section>
  </section>
</template>

<style scoped src="./epilogue.css"></style>
