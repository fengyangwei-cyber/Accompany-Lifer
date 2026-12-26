<script setup lang="ts">
import { computed } from 'vue'
import { getClue } from '@/systems/content/clueCatalog'

const props = defineProps<{
  clueId: string
  title: string
  description: string
}>()

const emit = defineEmits<{
  advance: []
}>()

const clue = computed(() => getClue(props.clueId))
</script>

<template>
  <article class="clue-card" role="button" tabindex="0" @click="emit('advance')">
    <p class="clue-card__eyebrow">
      线索已记录<template v-if="clue?.number"> · 线索 {{ clue.number }}</template>
    </p>
    <h2 class="clue-card__title">{{ title }}</h2>
    <p v-if="clue?.quote" class="clue-card__quote">“{{ clue.quote }}”</p>
    <p class="clue-card__description">{{ description }}</p>
    <button class="clue-card__button" type="button" @click.stop="emit('advance')">
      收下线索，继续
    </button>
  </article>
</template>

<style scoped>
.clue-card {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  min-height: 300px;
  padding: var(--space-6);
  border: 1px solid var(--scene-accent);
  border-radius: var(--radius-lg);
  background: var(--scene-surface);
  color: var(--scene-text);
  box-shadow: var(--scene-card-shadow);
  cursor: pointer;
  outline: none;
  animation: clue-card-in 0.32s ease;
}

.clue-card:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 3px;
}

.clue-card__eyebrow {
  margin: 0;
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.16em;
}

.clue-card__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.04em;
}

.clue-card__quote {
  margin: var(--space-2) 0 0;
  color: var(--scene-text);
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  text-align: center;
}

.clue-card__description {
  margin: 0;
  color: var(--scene-text);
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  line-height: 1.9;
}

.clue-card__button {
  align-self: flex-start;
  margin-top: auto;
  padding: var(--space-2) var(--space-4);
  border: 1px solid var(--scene-accent);
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  transition:
    background-color 0.2s ease,
    color 0.2s ease;
}

.clue-card__button:hover {
  background: var(--scene-accent);
  color: var(--scene-button-text);
}

@keyframes clue-card-in {
  from {
    opacity: 0;
    transform: translateY(8px);
  }

  to {
    opacity: 1;
    transform: translateY(0);
  }
}
</style>
