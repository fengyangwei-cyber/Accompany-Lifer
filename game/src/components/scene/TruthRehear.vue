<script setup lang="ts">
import { onBeforeUnmount, ref } from 'vue'
import type { RehearingNode } from '@/systems/narrative/sceneLoader'
import { useAudioStore } from '@/stores/audio'

const props = defineProps<{
  node: RehearingNode
}>()

const emit = defineEmits<{
  advance: []
}>()

const audio = useAudioStore()
const phase = ref<'false' | 'restoring' | 'heard'>('false')
let timer: ReturnType<typeof setTimeout> | null = null

function clearTimer() {
  if (timer) {
    clearTimeout(timer)
    timer = null
  }
}

function restoreMissingSounds() {
  if (phase.value !== 'false') {
    return
  }
  phase.value = 'restoring'
  audio.playSoundCardSequence(props.node.restored_audio_ids)
  timer = setTimeout(() => {
    phase.value = 'heard'
    audio.setBgm('truth')
    timer = null
  }, 900)
}

function continueStory() {
  if (phase.value === 'heard') {
    emit('advance')
  }
}

onBeforeUnmount(clearTimer)
</script>

<template>
  <section class="truth-rehear" :class="`truth-rehear--${phase}`" aria-live="polite" @click.stop>
    <header class="truth-rehear__header">
      <p class="truth-rehear__eyebrow">{{ node.eyebrow ?? '听见之后，再听一次' }}</p>
      <h2 class="truth-rehear__title">{{ node.title }}</h2>
    </header>

    <template v-if="phase !== 'heard'">
      <div class="truth-rehear__memory">
        <p class="truth-rehear__label">{{ node.false_label }}</p>
        <blockquote>{{ node.false_memory }}</blockquote>
      </div>

      <div class="truth-rehear__sounds" aria-label="当时听见的声音">
        <span v-for="sound in node.initial_sounds" :key="sound" class="sound-chip">
          {{ sound }}
        </span>
      </div>

      <div class="truth-rehear__restore">
        <button
          type="button"
          class="truth-rehear__button truth-rehear__button--primary"
          :disabled="phase === 'restoring'"
          @click.stop="restoreMissingSounds"
        >
          {{ phase === 'restoring' ? '正在把遗漏的声音放回原位…' : node.restore_action }}
        </button>
        <p>记忆不会改写，但被漏掉的声音可以重新回到它发生的位置。</p>
      </div>
    </template>

    <template v-else>
      <div class="truth-rehear__memory truth-rehear__memory--heard">
        <p class="truth-rehear__label">{{ node.heard_label }}</p>
        <div class="truth-rehear__sound-return">
          <span class="truth-rehear__return-prefix">刚才缺席的声音，回来了</span>
          <span
            v-for="(sound, index) in node.restored_sounds"
            :key="sound"
            class="sound-chip sound-chip--returned"
            :style="{ '--sound-index': index }"
          >
            {{ sound }}
          </span>
        </div>
        <div class="truth-rehear__lines">
          <p
            v-for="(line, index) in node.reveal_lines"
            :key="line"
            class="truth-rehear__line"
            :style="{ '--line-index': index }"
          >
            {{ line }}
          </p>
        </div>
        <p class="truth-rehear__closing">{{ node.closing }}</p>
      </div>

      <footer class="truth-rehear__footer">
        <button
          type="button"
          class="truth-rehear__button truth-rehear__button--primary"
          @click.stop="continueStory"
        >
          {{ node.continue_label }}
        </button>
      </footer>
    </template>
  </section>
</template>

<style scoped>
.truth-rehear {
  display: grid;
  gap: var(--space-4);
  padding: var(--space-5);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-lg);
  background: var(--scene-surface);
  color: var(--scene-text);
  box-shadow: var(--scene-card-shadow);
  backdrop-filter: blur(12px);
}

.truth-rehear--heard {
  border-color: color-mix(in srgb, var(--scene-accent) 68%, #ffd89c 32%);
  background:
    linear-gradient(145deg, rgb(18 28 46 / 92%), rgb(30 34 42 / 88%)),
    var(--scene-surface);
}

.truth-rehear__eyebrow,
.truth-rehear__label {
  margin: 0;
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.14em;
}

.truth-rehear__title {
  margin: var(--space-1) 0 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.04em;
}

.truth-rehear__memory {
  display: grid;
  gap: var(--space-3);
  padding: var(--space-4);
  border-left: 2px solid var(--scene-accent);
  border-radius: var(--radius-md);
  background: rgb(5 10 20 / 30%);
}

.truth-rehear__memory blockquote {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  font-style: italic;
  line-height: 1.9;
}

.truth-rehear__sounds,
.truth-rehear__sound-return {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}

.sound-chip {
  padding: 5px 10px;
  border: 1px solid var(--scene-border);
  border-radius: 999px;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: 12px;
}

.truth-rehear__return-prefix {
  margin-right: var(--space-1);
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.sound-chip--returned {
  border-color: #e6c58f;
  background: rgb(230 197 143 / 14%);
  color: #ffe2b2;
  animation: returned-sound 0.55s ease both;
  animation-delay: calc(var(--sound-index) * 170ms);
}

.truth-rehear__lines {
  display: grid;
  gap: var(--space-2);
}

.truth-rehear__line {
  margin: 0;
  color: var(--scene-text);
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.85;
  animation: line-return 0.65s ease both;
  animation-delay: calc(0.35s + var(--line-index) * 0.45s);
}

.truth-rehear__closing {
  margin: var(--space-2) 0 0;
  padding-top: var(--space-3);
  border-top: 1px dashed var(--scene-border);
  color: #ffe7be;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.9;
  animation: line-return 0.8s ease 1.55s both;
}

.truth-rehear__restore,
.truth-rehear__footer {
  display: grid;
  justify-items: start;
  gap: var(--space-2);
}

.truth-rehear__restore p {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.truth-rehear__button {
  min-height: 44px;
  padding: 0 var(--space-5);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
  cursor: pointer;
}

.truth-rehear__button--primary {
  border-color: var(--scene-accent);
  background: var(--scene-accent);
  color: var(--scene-button-text);
}

.truth-rehear__button:disabled {
  cursor: wait;
  opacity: 0.72;
}

.truth-rehear__button:focus-visible {
  outline: 2px solid #ffe2b2;
  outline-offset: 3px;
}

@keyframes returned-sound {
  from {
    opacity: 0;
    transform: translateY(6px);
  }

  to {
    opacity: 1;
    transform: translateY(0);
  }
}

@keyframes line-return {
  from {
    opacity: 0;
    transform: translateY(10px);
  }

  to {
    opacity: 1;
    transform: translateY(0);
  }
}

@media (prefers-reduced-motion: reduce) {
  .sound-chip--returned,
  .truth-rehear__line,
  .truth-rehear__closing {
    animation: none;
  }
}
</style>
