<script setup lang="ts">
import { watch } from 'vue'
import { useAudioStore } from '@/stores/audio'
import { useSettingsStore } from '@/stores/settings'
import { setVoiceoverVolume, stopVoiceover } from '@/systems/audio/voiceoverPlayer'

const props = defineProps<{ open: boolean }>()

const emit = defineEmits<{
  close: []
}>()

const audio = useAudioStore()
const settings = useSettingsStore()

// 设置面板中的音量滑块与音频总线实时联动
watch(
  () => settings.musicVolume,
  (value) => audio.setVolume('music', value),
  { immediate: true },
)
watch(
  () => settings.sfxVolume,
  (value) => audio.setVolume('sfx', value),
  { immediate: true },
)
watch(
  () => settings.ambientVolume,
  (value) => audio.setVolume('ambient', value),
  { immediate: true },
)
watch(
  () => settings.muted,
  (value) => audio.setMuted(value),
  { immediate: true },
)
watch(
  () => [settings.voiceEnabled, settings.muted, settings.voiceVolume] as const,
  ([enabled, muted, volume]) => {
    if (!enabled || muted) {
      stopVoiceover()
    } else {
      setVoiceoverVolume(volume)
    }
  },
  { immediate: true },
)

function handleClose() {
  emit('close')
}
</script>

<template>
  <Teleport to="body">
    <Transition name="settings-modal">
      <div
        v-if="props.open"
        class="settings-modal"
        role="dialog"
        aria-modal="true"
        aria-label="设置"
        @click.self="handleClose"
      >
        <section class="settings-panel">
          <header class="settings-panel__header">
            <h2 class="settings-panel__title">设置</h2>
            <button type="button" class="settings-panel__close" aria-label="关闭设置" @click="handleClose">
              ×
            </button>
          </header>

          <label class="settings-row settings-row--toggle">
            <span class="settings-row__label">一键静音</span>
            <input
              v-model="settings.muted"
              type="checkbox"
              class="settings-switch"
              :aria-label="settings.muted ? '取消静音' : '开启静音'"
            />
          </label>

          <label class="settings-row settings-row--toggle">
            <span class="settings-row__label">角色配音</span>
            <input
              v-model="settings.voiceEnabled"
              type="checkbox"
              class="settings-switch"
              :aria-label="settings.voiceEnabled ? '关闭角色配音' : '开启角色配音'"
            />
          </label>

          <label class="settings-row">
            <span class="settings-row__label">音乐</span>
            <input
              v-model.number="settings.musicVolume"
              type="range"
              min="0"
              max="1"
              step="0.05"
              class="settings-slider"
              aria-label="音乐音量"
            />
            <span class="settings-row__value">{{ Math.round(settings.musicVolume * 100) }}%</span>
          </label>

          <label class="settings-row">
            <span class="settings-row__label">音效</span>
            <input
              v-model.number="settings.sfxVolume"
              type="range"
              min="0"
              max="1"
              step="0.05"
              class="settings-slider"
              aria-label="音效音量"
            />
            <span class="settings-row__value">{{ Math.round(settings.sfxVolume * 100) }}%</span>
          </label>

          <label class="settings-row">
            <span class="settings-row__label">环境声</span>
            <input
              v-model.number="settings.ambientVolume"
              type="range"
              min="0"
              max="1"
              step="0.05"
              class="settings-slider"
              aria-label="环境声音量"
            />
            <span class="settings-row__value">{{ Math.round(settings.ambientVolume * 100) }}%</span>
          </label>

          <label class="settings-row">
            <span class="settings-row__label">配音</span>
            <input
              v-model.number="settings.voiceVolume"
              type="range"
              min="0"
              max="1"
              step="0.05"
              class="settings-slider"
              aria-label="角色配音音量"
            />
            <span class="settings-row__value">{{ Math.round(settings.voiceVolume * 100) }}%</span>
          </label>

          <p class="settings-panel__note">环境声不盖台词，音乐不压证据音效。角色语音支持单独开关与调节；正式真人录音可按同一角色文件替换。</p>
        </section>
      </div>
    </Transition>
  </Teleport>
</template>

<style scoped>
.settings-modal {
  position: fixed;
  inset: 0;
  z-index: 60;
  display: grid;
  place-items: center;
  padding: var(--space-4);
  background: rgb(5 6 10 / 55%);
}

.settings-panel {
  width: min(420px, 100%);
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-6);
  border: 1px solid rgb(255 255 255 / 14%);
  border-radius: var(--radius-lg);
  background: rgb(16 20 30 / 92%);
  backdrop-filter: blur(10px);
  color: #e8e6de;
  box-shadow: 0 24px 64px rgb(0 0 0 / 45%);
}

.settings-panel__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.settings-panel__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.08em;
}

.settings-panel__close {
  width: 34px;
  height: 34px;
  border: 1px solid rgb(255 255 255 / 22%);
  border-radius: var(--radius-md);
  background: transparent;
  color: inherit;
  font-size: 18px;
  line-height: 1;
  cursor: pointer;
  transition: border-color 0.2s ease;
}

.settings-panel__close:hover {
  border-color: var(--color-accent);
}

.settings-row {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}

.settings-row__label {
  flex: 0 0 72px;
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
}

.settings-row__value {
  flex: 0 0 44px;
  color: rgb(232 230 222 / 62%);
  font-family: var(--font-mono);
  font-size: var(--font-size-sm);
  text-align: right;
}

.settings-slider {
  flex: 1;
  accent-color: var(--color-accent);
}

.settings-switch {
  width: 20px;
  height: 20px;
  accent-color: var(--color-accent);
}

.settings-panel__note {
  margin: var(--space-2) 0 0;
  color: rgb(232 230 222 / 55%);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  line-height: 1.7;
}

.settings-modal-enter-active,
.settings-modal-leave-active {
  transition: opacity 0.25s ease;
}

.settings-modal-enter-from,
.settings-modal-leave-to {
  opacity: 0;
}
</style>
