<script setup lang="ts">
import { computed, ref } from 'vue'
import {
  composeMessage,
  getDefaultMessageCombo,
  listMessageModules,
  orderMessageModules,
  resolveMessageReply,
} from '@/systems/content/messageCatalog'
import { useGameStore } from '@/stores/game'
import { visibleNodeHint } from '@/systems/content/playerCopy'

const props = defineProps<{
  prompt?: string
  hint?: string
}>()

const hintText = computed(() => visibleNodeHint(props.hint))

const game = useGameStore()
const modules = listMessageModules()
const selected = ref<string[]>(getDefaultMessageCombo())
const busy = ref(false)

const orderedSelected = computed(() => orderMessageModules(selected.value))
const previewText = computed(() => composeMessage(selected.value))
const reply = computed(() => resolveMessageReply(selected.value))
const comboLabel = computed(() => {
  if (orderedSelected.value.length === 0) {
    return '无'
  }
  return orderedSelected.value
    .map((id) => modules.find((item) => item.id === id)?.index ?? id)
    .join(' + ')
})

function toggle(moduleId: string) {
  selected.value = selected.value.includes(moduleId)
    ? selected.value.filter((id) => id !== moduleId)
    : [...selected.value, moduleId]
}

function resetDefault() {
  selected.value = getDefaultMessageCombo()
}

function clearAll() {
  selected.value = []
}

async function handleSubmit() {
  if (busy.value || selected.value.length === 0) {
    return
  }
  busy.value = true
  try {
    await game.submitComposer(selected.value)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <section class="composer">
    <header class="composer__header">
      <p class="composer__eyebrow">消息拼句器</p>
      <h2 class="composer__prompt">{{ prompt ?? '拼一条发给小满的消息' }}</h2>
      <p v-if="hintText" class="composer__hint">{{ hintText }}</p>
    </header>

    <div class="composer__modules" role="group" aria-label="消息模块">
      <button
        v-for="module in modules"
        :key="module.id"
        type="button"
        class="module-card"
        :class="{ 'module-card--selected': selected.includes(module.id) }"
        :aria-pressed="selected.includes(module.id)"
        @click="toggle(module.id)"
      >
        <span class="module-card__index">{{ module.index }}</span>
        <span class="module-card__body">
          <span class="module-card__text">{{ module.text }}</span>
          <span class="module-card__meaning">{{ module.meaning }}</span>
        </span>
      </button>
    </div>

    <div class="composer__result">
      <section class="composer__preview">
        <h3 class="composer__section-title">拼合预览</h3>
        <p v-if="previewText" class="composer__message">{{ previewText }}</p>
        <p v-else class="composer__empty">还没有选择任何模块。</p>
        <p class="composer__combo">已选模块：{{ comboLabel }}</p>
      </section>

      <section class="composer__reply">
        <h3 class="composer__section-title">小满的回复</h3>
        <p class="composer__reply-label">{{ reply.label }}</p>
        <p class="composer__reply-text">“{{ reply.reply }}”</p>
        <p class="composer__reply-note">{{ reply.note }}</p>
      </section>
    </div>

    <footer class="composer__actions">
      <button type="button" class="composer-button" @click="resetDefault">
        恢复默认组合
      </button>
      <button type="button" class="composer-button" @click="clearAll">清空</button>
      <button
        type="button"
        class="composer-button composer-button--primary"
        :disabled="busy || selected.length === 0"
        @click="handleSubmit"
      >
        发出这条消息
      </button>
    </footer>
  </section>
</template>

<style scoped>
.composer {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-5);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-lg);
  background: var(--scene-surface);
  color: var(--scene-text);
  box-shadow: var(--scene-card-shadow);
}

.composer__eyebrow {
  margin: 0 0 var(--space-1);
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.16em;
}

.composer__prompt {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.04em;
}

.composer__hint {
  margin: var(--space-2) 0 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.composer__modules {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
  gap: var(--space-2);
}

.module-card {
  display: flex;
  align-items: flex-start;
  gap: var(--space-2);
  padding: var(--space-3);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--scene-surface) 82%, transparent);
  color: var(--scene-text);
  font: inherit;
  text-align: left;
  transition:
    border-color 0.2s ease,
    background-color 0.2s ease,
    transform 0.2s ease;
}

.module-card:hover {
  border-color: var(--scene-accent);
  transform: translateY(-1px);
}

.module-card--selected {
  border-color: var(--scene-accent);
  background: color-mix(in srgb, var(--scene-accent) 14%, var(--scene-surface));
}

.module-card:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 2px;
}

.module-card__index {
  flex-shrink: 0;
  color: var(--scene-accent);
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
}

.module-card__body {
  display: grid;
  gap: 2px;
}

.module-card__text {
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
}

.module-card__meaning {
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.composer__result {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: var(--space-4);
}

.composer__preview,
.composer__reply {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-4);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--scene-surface) 70%, transparent);
}

.composer__section-title {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.1em;
}

.composer__message {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.9;
}

.composer__empty {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.composer__combo {
  margin: auto 0 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.composer__reply-label {
  margin: 0;
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.composer__reply-text {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.8;
}

.composer__reply-note {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  line-height: 1.7;
}

.composer__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}

.composer-button {
  min-height: 40px;
  padding: 0 var(--space-4);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  transition: border-color 0.2s ease;
}

.composer-button:hover:not(:disabled) {
  border-color: var(--scene-accent);
}

.composer-button:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 2px;
}

.composer-button:disabled {
  cursor: not-allowed;
  opacity: 0.45;
}

.composer-button--primary {
  margin-left: auto;
  border-color: var(--scene-accent);
  background: var(--scene-accent);
  color: var(--scene-button-text);
  font-size: var(--font-size-md);
}

@media (max-width: 760px) {
  .composer__result {
    grid-template-columns: 1fr;
  }

  .composer-button--primary {
    margin-left: 0;
  }
}
</style>
