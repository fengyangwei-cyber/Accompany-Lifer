<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { listClues } from '@/systems/content/clueCatalog'

const props = defineProps<{
  unlockedIds: readonly string[]
  highlightId?: string | null
}>()

const clues = listClues()
const unlockedSet = computed(() => new Set(props.unlockedIds))
const selectedId = ref<string>()
const collected = computed(() => clues.filter(clue => unlockedSet.value.has(clue.id)))
const unlockedCount = computed(() => collected.value.length)
const selected = computed(() => collected.value.find(clue => clue.id === selectedId.value)
  ?? collected.value.at(-1))

watch(() => props.highlightId ?? props.unlockedIds.at(-1), (id) => {
  selectedId.value = id
}, { immediate: true })
</script>

<template>
  <section class="clue-book" aria-label="线索册">
    <header class="clue-book__header">
      <h2 class="clue-book__title">线索册</h2>
      <p class="clue-book__count">已收录 {{ unlockedCount }} / {{ clues.length }}</p>
    </header>

    <div class="clue-book__progress" aria-hidden="true">
      <span :style="{ width: (100 * unlockedCount / clues.length) + '%' }" />
    </div>
    <nav v-if="selected" class="clue-book__index" aria-label="按编号翻阅线索">
      <button v-for="clue in clues" :key="clue.id" type="button"
        :disabled="!unlockedSet.has(clue.id)"
        :aria-pressed="clue.id === selected.id"
        :title="unlockedSet.has(clue.id) ? clue.name : '尚未收录'"
        :aria-label="clue.number + ' · ' + (unlockedSet.has(clue.id) ? clue.name : '尚未收录')"
        @click="selectedId = clue.id">{{ clue.number }}</button>
    </nav>
    <article v-if="selected" :key="selected.id" class="clue-item" aria-live="polite">
      <p class="clue-item__meta">{{ selected.number }} · {{ selected.category }}</p>
      <h3 class="clue-item__name">{{ selected.name }}</h3>
      <p v-if="selected.quote" class="clue-item__quote">“{{ selected.quote }}”</p>
      <p class="clue-item__text">{{ selected.notebook_text }}</p>
    </article>
    <div v-else class="clue-book__empty">
      <p>雨夜手记</p>
      <p>听见旧物的第一段往事后，<br>线索会记在这里。</p>
    </div>
  </section>
</template>

<style scoped>
.clue-book {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}

.clue-book__header {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-3);
}

.clue-book__title {
  margin: 0;
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-lg);
  letter-spacing: 0.08em;
}

.clue-book__count {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}


.clue-book__progress {
  height: 3px;
  background: rgb(255 255 255 / 10%);
}
.clue-book__progress span {
  display: block;
  height: 100%;
  background: #e4c594;
  transition: width .3s;
}
.clue-book__index {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 6px;
}
.clue-book__index button {
  min-height: 36px;
  border-radius: 8px;
  border: 1px solid var(--scene-border);
  background: #243245;
  color: var(--scene-text);
  font-variant-numeric: tabular-nums;
}
.clue-book__index button:disabled {
  color: #8993a6;
  background: transparent;
  border-color: transparent;
  cursor: default;
}
.clue-book__index button:enabled:hover { border-color: #e4c594; }
.clue-book__index button[aria-pressed="true"] { background: #e4c594; color: #201c18; }
.clue-book__empty {
  margin: 10% auto;
  text-align: center;
  font-size: 14px;
  color: var(--scene-muted);
}
.clue-book__empty p:first-child { color: #e4c594; letter-spacing: .25em; }
.clue-item {
  padding: var(--space-4);
  border: 1px solid var(--scene-border);
  border-left: 3px solid var(--scene-accent);
  border-radius: var(--radius-md);
  background: var(--scene-surface);
  color: var(--scene-text);
  transition:
    border-color 0.2s ease,
    opacity 0.2s ease;
}

.clue-item__meta {
  margin: 0 0 var(--space-1);
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.06em;
}

.clue-item__name {
  margin: 0;
  color: inherit;
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  font-weight: 600;
}

.clue-item__quote {
  margin: var(--space-2) 0 0;
  color: var(--scene-text);
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
}

.clue-item__text {
  margin: var(--space-2) 0 0;
  color: inherit;
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
  line-height: 1.8;
}

</style>
