<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import ItemStoryCard from '@/components/archive/ItemStoryCard.vue'
import BackButton from '@/components/ui/BackButton.vue'
import { archiveContent } from '@/systems/content/archiveCatalog'
import { listClues } from '@/systems/content/clueCatalog'
import { endingCatalog } from '@/systems/content/endingCatalog'
import { listItemStories } from '@/systems/content/itemStoryCatalog'
import { useAudioStore } from '@/stores/audio'
import { useGameStore } from '@/stores/game'

const game = useGameStore()
const audio = useAudioStore()
const router = useRouter()
const clues = listClues()
const itemStories = listItemStories()

onMounted(() => {
  game.refreshGallery()
  audio.setBgm('warm')
})

const unlockedClues = computed(() => new Set(game.clueIds))
const unlockedEndings = computed(() => new Set(game.endingsUnlocked))
const unlockedEndingCount = computed(
  () => endingCatalog.filter((ending) => unlockedEndings.value.has(ending.id)).length,
)

async function startSecondRun() {
  await game.startNewGame()
  await router.push('/office')
}
</script>

<template>
  <main class="archive-page">
    <nav class="archive-page__nav" aria-label="页面导航">
      <BackButton />
    </nav>
    <header class="archive-page__header">
      <p class="archive-page__eyebrow">第一案《偏向你的伞》</p>
      <h1 class="archive-page__title">{{ archiveContent.title }}</h1>
      <p class="archive-page__subtitle">{{ archiveContent.subtitle }}</p>
    </header>

    <section class="archive-guide">
      <p class="archive-guide__quote">“{{ archiveContent.second_run_guide }}”</p>
      <p class="archive-guide__note">{{ archiveContent.second_run_note }}</p>
    </section>

    <section class="archive-section archive-section--stories">
      <h2 class="archive-section__title">
        旧物志
        <span>把没听完的话，留在这里</span>
      </h2>
      <ItemStoryCard
        v-for="item in itemStories"
        :key="item.id"
        :item="item"
        :unlocked="game.clueIds.includes(item.unlock_clue_id)"
        :repair-style="game.variables.repair_style"
      />
    </section>

    <section class="archive-section">
      <h2 class="archive-section__title">
        伞的归宿
        <span>{{ unlockedEndingCount }} / {{ endingCatalog.length }}</span>
      </h2>
      <div class="ending-grid">
        <article
          v-for="ending in endingCatalog"
          :key="ending.id"
          class="gallery-card"
          :class="{ 'gallery-card--locked': !unlockedEndings.has(ending.id) }"
          :data-ending-id="ending.id"
        >
          <template v-if="unlockedEndings.has(ending.id)">
            <p class="gallery-card__order">{{ ending.gallery_order }}</p>
            <h3 class="gallery-card__name">{{ ending.gallery_name }}</h3>
            <p class="gallery-card__title">
              {{ ending.title }}
              <template v-if="ending.variant_label"> · {{ ending.variant_label }}</template>
            </p>
            <p class="gallery-card__verdict">{{ ending.gallery_verdict }}</p>
            <p class="gallery-card__closing">{{ ending.closing }}</p>
            <p v-if="ending.archive_guide" class="gallery-card__guide">
              “{{ ending.archive_guide }}”
            </p>
            <p v-if="ending.archive_hint" class="gallery-card__hint">
              {{ ending.archive_hint }}
            </p>
          </template>
          <template v-else>
            <p class="gallery-card__order">结局 {{ ending.order }}</p>
            <h3 class="gallery-card__name">尚未抵达</h3>
            <p class="gallery-card__locked-text">
              还有一条路没有被走到。{{ archiveContent.second_run_guide }}
            </p>
          </template>
        </article>
      </div>
    </section>

    <section class="archive-section">
      <h2 class="archive-section__title">
        线索档案
        <span>{{ unlockedClues.size }} / {{ clues.length }}</span>
      </h2>
      <ul class="archive-clues">
        <li
          v-for="clue in clues"
          :key="clue.id"
          class="archive-clue"
          :class="{
            'archive-clue--locked': !unlockedClues.has(clue.id),
            'archive-clue--quote': Boolean(clue.quote) && unlockedClues.has(clue.id),
          }"
        >
          <template v-if="unlockedClues.has(clue.id)">
            <p class="archive-clue__meta">线索 {{ clue.number }} · {{ clue.name }}</p>
            <p v-if="clue.quote" class="archive-clue__quote">“{{ clue.quote }}”</p>
            <p class="archive-clue__text">{{ clue.notebook_text }}</p>
          </template>
          <template v-else>
            <p class="archive-clue__meta">线索 {{ clue.number }}</p>
            <p class="archive-clue__text">{{ archiveContent.locked_clue_hint }}</p>
          </template>
        </li>
      </ul>
    </section>

    <footer class="archive-page__actions">
      <button type="button" class="archive-button archive-button--primary" @click="startSecondRun">
        开始二周目（保留图鉴）
      </button>
      <RouterLink class="archive-button" to="/">回到标题页</RouterLink>
    </footer>
  </main>
</template>

<style scoped>
.archive-page {
  min-height: 100vh;
  max-width: var(--page-max-width);
  margin: 0 auto;
  padding: var(--space-6) clamp(var(--space-4), 4vw, var(--space-6)) var(--space-7);
  color: var(--color-reality-text);
}

.archive-page__nav {
  display: flex;
  margin-bottom: var(--space-4);
}

.archive-page__eyebrow {
  margin: 0 0 var(--space-1);
  color: var(--color-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.18em;
}

.archive-page__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: clamp(28px, 4vw, 38px);
  letter-spacing: 0.06em;
}

.archive-page__subtitle {
  margin: var(--space-2) 0 0;
  color: var(--color-text-secondary);
  font-size: var(--font-size-md);
}

.archive-guide {
  margin-top: var(--space-5);
  padding: var(--space-4) var(--space-5);
  border: 1px solid var(--color-reality-border);
  border-left: 3px solid var(--color-accent);
  border-radius: var(--radius-md);
  background: rgb(255 255 255 / 55%);
}

.archive-guide__quote {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.9;
}

.archive-guide__note {
  margin: var(--space-2) 0 0;
  color: var(--color-text-secondary);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.archive-section {
  margin-top: var(--space-6);
}

.archive-section__title {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-3);
  margin: 0 0 var(--space-3);
  font-family: var(--font-sans);
  font-size: var(--font-size-lg);
  letter-spacing: 0.08em;
}

.archive-section__title span {
  color: var(--color-text-secondary);
  font-family: var(--font-mono);
  font-size: var(--font-size-sm);
}

.ending-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
  gap: var(--space-4);
}

.gallery-card {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-4);
  border: 1px solid var(--color-reality-border);
  border-top: 3px solid var(--color-accent);
  border-radius: var(--radius-md);
  background: #fffdf8;
}

.gallery-card--locked {
  border-style: dashed;
  border-top-style: dashed;
  border-top-color: var(--color-reality-border);
  background: transparent;
  color: var(--color-text-secondary);
}

.gallery-card__order {
  margin: 0;
  color: var(--color-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.1em;
}

.gallery-card--locked .gallery-card__order {
  color: var(--color-text-secondary);
}

.gallery-card__name {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.04em;
}

.gallery-card__title {
  margin: 0;
  color: var(--color-text-secondary);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.gallery-card__verdict {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
}

.gallery-card__closing,
.gallery-card__locked-text {
  margin: 0;
  color: var(--color-text-secondary);
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
  line-height: 1.8;
}

.gallery-card__guide {
  margin: var(--space-2) 0 0;
  color: var(--color-accent);
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
}

.gallery-card__hint {
  margin: 0;
  color: var(--color-text-secondary);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  line-height: 1.7;
}

.archive-clues {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: var(--space-3);
  margin: 0;
  padding: 0;
  list-style: none;
}

.archive-clue {
  padding: var(--space-3);
  border: 1px solid var(--color-reality-border);
  border-left: 3px solid var(--color-accent);
  border-radius: var(--radius-md);
  background: rgb(255 255 255 / 55%);
}

.archive-clue--locked {
  border-style: dashed;
  border-left-style: dashed;
  border-left-color: var(--color-reality-border);
  background: transparent;
  color: var(--color-text-secondary);
}

.archive-clue__meta {
  margin: 0 0 var(--space-1);
  color: var(--color-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.archive-clue--locked .archive-clue__meta {
  color: var(--color-text-secondary);
}

.archive-clue__quote {
  margin: 0 0 var(--space-1);
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
}

.archive-clue__text {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
  line-height: 1.8;
}

.archive-page__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-3);
  margin-top: var(--space-6);
}

.archive-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 44px;
  padding: 0 var(--space-5);
  border: 1px solid var(--color-reality-border);
  border-radius: var(--radius-md);
  background: #fffdf8;
  color: var(--color-reality-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
  text-decoration: none;
  transition: border-color 0.2s ease;
}

.archive-button:hover {
  border-color: var(--color-accent);
}

.archive-button--primary {
  border-color: var(--color-accent);
  background: var(--color-accent);
  color: #fff;
}
</style>
