<script setup lang="ts">
import EpilogueFilm from '@/components/ending-card/EpilogueFilm.vue'
import { computed, onMounted, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import {
  getEndingContent,
  getEndingParagraphs,
  getEndingVariantLabel,
} from '@/systems/content/endingCatalog'
import { useAudioStore } from '@/stores/audio'
import { useGameStore } from '@/stores/game'

const game = useGameStore()
const audio = useAudioStore()

onMounted(() => {
  game.refreshGallery()
  if (!game.endingResolution) audio.setBgm('ending')
})

const reading = ref(false)
watch(reading, open => { if (open) audio.setBgm('ending') }, { flush: 'post' })
const resolution = computed(() => game.endingResolution)
const content = computed(() =>
  resolution.value ? (getEndingContent(resolution.value.ending_id) ?? null) : null,
)
const paragraphs = computed(() =>
  content.value && resolution.value
    ? getEndingParagraphs(content.value, resolution.value.variant)
    : [],
)
const variantLabel = computed(() =>
  content.value && resolution.value
    ? getEndingVariantLabel(content.value, resolution.value.variant)
    : '',
)
</script>

<template>
  <main class="ending-page">
    <section v-if="!resolution || !content" class="ending-empty">
      <p class="ending-empty__eyebrow">结局卡</p>
      <h1 class="ending-empty__title">还没有抵达任何结局</h1>
      <p class="ending-empty__text">
        从标题页开始或继续游戏，走过第六场的最终行动后，结局会出现在这里。
      </p>
      <div class="ending-empty__actions">
        <RouterLink class="ending-link ending-link--primary" to="/">回到标题页</RouterLink>
        <RouterLink class="ending-link" to="/archive">查看结局图鉴</RouterLink>
      </div>
    </section>

    <EpilogueFilm
      v-else-if="!reading"
      :result="resolution"
      :title="content.title"
      @record="reading = true"
    />
    <article
      v-else
      class="ending-card"
      :data-ending-id="resolution.ending_id"
      :data-ending-variant="resolution.variant"
    >
      <header class="ending-card__header">
        <p class="ending-card__eyebrow">
          结局图鉴已解锁 · {{ content.gallery_order }}
        </p>
        <h1 class="ending-card__title">{{ content.title }}</h1>
        <p v-if="variantLabel" class="ending-card__variant">{{ variantLabel }}</p>
        <p class="ending-card__closing">{{ content.closing }}</p>
        <p class="ending-card__gallery">
          “{{ content.gallery_name }}”——{{ content.gallery_verdict }}
        </p>
      </header>

      <section v-if="resolution.archive_notes.length > 0" class="ending-card__notes">
        <h2 class="ending-card__section-title">档案备注</h2>
        <ul class="ending-card__note-list">
          <li v-for="note in resolution.archive_notes" :key="note">{{ note }}</li>
        </ul>
        <p class="ending-card__note-text">
          条件不足，本次行动降级为结局二《这次没去》。
        </p>
      </section>

      <section class="ending-card__text">
        <p v-for="(paragraph, index) in paragraphs" :key="index">{{ paragraph }}</p>
      </section>

      <section class="ending-card__record">
        <h2 class="ending-card__section-title">委托记录</h2>
        <p>{{ content.commission_record }}</p>

      </section>

      <aside class="desk-note">
        <strong><span class="jingjing-badge" aria-hidden="true"></span>鲸鲸留下的便签</strong>
        <p>主理人，灯我来关。你家里，有没有一件一直舍不得扔的旧东西？</p>
        <p>回到桌面再讲给我听吧。今晚，换我听你说。</p>
      </aside>
      <footer class="ending-card__footer">
        <button class="ending-link" @click="reading = false">重看尾声</button>
        <RouterLink class="ending-link ending-link--primary" to="/archive">
          查看结局图鉴与档案
        </RouterLink>
        <RouterLink class="ending-link" to="/">回到标题页</RouterLink>
      </footer>
    </article>
  </main>
</template>

<style scoped>
.ending-page {
  min-height: 100vh;
  padding: var(--space-6) clamp(var(--space-4), 5vw, var(--space-7)) var(--space-7);
  background:
    radial-gradient(circle at 50% 0%, rgb(255 250 240 / 92%) 0%, transparent 62%),
    var(--color-reality-bg);
  color: var(--color-reality-text);
}

.ending-empty,
.ending-card {
  max-width: 860px;
  margin: 0 auto;
  padding: clamp(var(--space-5), 4vw, var(--space-7));
  border: 1px solid var(--color-reality-border);
  border-radius: var(--radius-lg);
  background: rgb(255 255 255 / 62%);
  box-shadow: 0 18px 44px rgb(33 33 33 / 8%);
}

.ending-empty {
  margin-top: var(--space-7);
  text-align: center;
}

.ending-empty__eyebrow,
.ending-card__eyebrow {
  margin: 0 0 var(--space-2);
  color: var(--color-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.18em;
}

.ending-empty__title,
.ending-card__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: clamp(28px, 4vw, 38px);
  letter-spacing: 0.06em;
}

.ending-empty__text {
  max-width: 28em;
  margin: var(--space-4) auto 0;
  color: var(--color-text-secondary);
}

.ending-empty__actions,
.ending-card__footer {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  gap: var(--space-3);
  margin-top: var(--space-5);
}

.ending-card__header {
  text-align: center;
}

.ending-card__variant {
  margin: var(--space-2) 0 0;
  color: var(--color-text-secondary);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.ending-card__closing {
  margin: var(--space-5) auto 0;
  max-width: 30em;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.9;
}

.ending-card__gallery {
  margin: var(--space-3) 0 0;
  color: var(--color-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
}

.ending-card__notes {
  margin-top: var(--space-5);
  padding: var(--space-4);
  border: 1px solid var(--color-reality-border);
  border-left: 3px solid var(--color-accent);
  border-radius: var(--radius-md);
  background: rgb(255 255 255 / 55%);
}

.ending-card__section-title {
  margin: 0 0 var(--space-2);
  color: var(--color-text-secondary);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.14em;
}

.ending-card__note-list {
  margin: 0;
  padding-left: 1.2em;
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.ending-card__note-text {
  margin: var(--space-2) 0 0;
  color: var(--color-text-secondary);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.ending-card__text {
  display: grid;
  gap: var(--space-4);
  margin-top: var(--space-6);
  padding-top: var(--space-5);
  border-top: 1px solid var(--color-reality-border);
}

.ending-card__text p {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  line-height: 2;
}

.ending-card__record {
  margin-top: var(--space-5);
  padding: var(--space-4);
  border: 1px solid var(--color-reality-border);
  border-radius: var(--radius-md);
  background: rgb(255 255 255 / 45%);
}

.ending-card__record p {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
  line-height: 1.9;
}

.ending-card__anchor {
  margin-top: var(--space-2) !important;
  color: var(--color-text-secondary);
  font-family: var(--font-sans) !important;
}

.ending-link {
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

.ending-link:hover {
  border-color: var(--color-accent);
}

.ending-link:focus-visible {
  outline: 2px solid var(--color-accent);
  outline-offset: 2px;
}

.ending-link--primary {
  border-color: var(--color-accent);
  background: var(--color-accent);
  color: #fff;
}
.desk-note {
  margin: 24px 0;
  padding: 16px 22px;
  border-inline-start: 3px solid #bf915d;
  background: rgb(190 149 95 / 10%);
  line-height: 1.8;
}
.desk-note p { margin: 4px 0; }
</style>
