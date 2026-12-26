<script setup lang="ts">
import { computed } from 'vue'
import type { ChoiceOption } from '@/systems/narrative/sceneLoader'
import {
  visibleChoicePrompt,
  visibleNodeHint,
  visibleOptionNote,
} from '@/systems/content/playerCopy'

interface OptionStatus {
  done: boolean
  label: string
}

const props = defineProps<{
  prompt?: string
  hint?: string
  options: readonly ChoiceOption[]
  layout?: 'list' | 'grid'
  statuses?: Record<string, OptionStatus>
}>()

const emit = defineEmits<{
  select: [optionId: string]
}>()

const layoutClass = computed(() =>
  props.layout === 'grid' ? 'choice-list__options--grid' : 'choice-list__options--list',
)

const promptText = computed(() => visibleChoicePrompt(props.prompt))

const hintText = computed(() => visibleNodeHint(props.hint))

function noteText(note?: string): string {
  return visibleOptionNote(note)
}

function statusFor(optionId: string): OptionStatus | null {
  return props.statuses?.[optionId] ?? null
}
</script>

<template>
  <section class="choice-list">
    <header v-if="promptText || hintText" class="choice-list__header">
      <p v-if="promptText" class="choice-list__prompt">{{ promptText }}</p>
      <p v-if="hintText" class="choice-list__hint">{{ hintText }}</p>
    </header>

    <div class="choice-list__options" :class="layoutClass">
      <button
        v-for="(option, index) in options"
        :key="option.id"
        type="button"
        class="choice-option"
        @click="emit('select', option.id)"
      >
        <span class="choice-option__index">{{ String(index + 1).padStart(2, '0') }}</span>
        <span class="choice-option__body">
          <span class="choice-option__title-row">
            <span class="choice-option__text">{{ option.text }}</span>
            <span
              v-if="statusFor(option.id)"
              class="choice-option__status"
              :class="{ 'choice-option__status--done': statusFor(option.id)?.done }"
            >
              {{ statusFor(option.id)?.label }}
            </span>
          </span>
          <span v-if="noteText(option.note)" class="choice-option__note">{{
            noteText(option.note)
          }}</span>
        </span>
      </button>
    </div>
  </section>
</template>

<style scoped>
.choice-list {
  display: grid;
  gap: var(--space-4);
}

.choice-list__prompt {
  margin: 0;
  color: var(--scene-text);
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  font-weight: 600;
  letter-spacing: 0.04em;
  text-shadow: 0 2px 14px rgb(0 0 0 / 62%);
}

.choice-list__hint {
  margin: var(--space-1) 0 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  text-shadow: 0 1px 10px rgb(0 0 0 / 55%);
}

.choice-list__options {
  display: grid;
  gap: var(--space-3);
}

.choice-list__options--grid {
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
}

.choice-option {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  width: 100%;
  padding: var(--space-4);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: var(--scene-surface);
  backdrop-filter: blur(12px);
  color: var(--scene-text);
  font: inherit;
  text-align: left;
  box-shadow: 0 10px 26px rgb(0 0 0 / 30%);
  transition:
    border-color 0.2s ease,
    transform 0.2s ease;
}

.choice-option:hover {
  border-color: var(--scene-accent);
  transform: translateY(-1px);
}

.choice-option:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 2px;
}

.choice-option__index {
  padding-top: 2px;
  color: var(--scene-accent);
  font-family: var(--font-mono);
  font-size: var(--font-size-sm);
}

.choice-option__body {
  display: grid;
  gap: var(--space-1);
  flex: 1;
}

.choice-option__title-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-2);
}

.choice-option__text {
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  font-weight: 600;
}

.choice-option__status {
  flex-shrink: 0;
  padding: 2px var(--space-2);
  border: 1px solid var(--scene-border);
  border-radius: 999px;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: 12px;
  white-space: nowrap;
}

.choice-option__status--done {
  border-color: var(--scene-accent);
  background: color-mix(in srgb, var(--scene-accent) 14%, transparent);
  color: var(--scene-accent);
}

.choice-option__note {
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}
</style>
