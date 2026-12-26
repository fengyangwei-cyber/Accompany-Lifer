<script setup lang="ts">
import type { RepairStyle } from '@/types/game'
import type { ItemStory } from '@/systems/content/itemStoryCatalog'

const props = defineProps<{
  item: ItemStory
  unlocked: boolean
  repairStyle: RepairStyle
}>()
</script>

<template>
  <article class="item-story" :class="{ 'item-story--locked': !props.unlocked }">
    <template v-if="props.unlocked">
      <header class="item-story__header">
        <div>
          <p class="item-story__order">{{ props.item.order }}</p>
          <h3 class="item-story__title">{{ props.item.title }}</h3>
          <p class="item-story__object">{{ props.item.object }}</p>
        </div>
        <p class="item-story__subtitle">{{ props.item.subtitle }}</p>
      </header>

      <div class="item-story__sections">
        <section class="story-layer story-layer--believed">
          <p class="story-layer__label">{{ props.item.believed_title }}</p>
          <p class="story-layer__text">{{ props.item.believed_text }}</p>
        </section>
        <section class="story-layer story-layer--missed">
          <p class="story-layer__label">{{ props.item.missed_title }}</p>
          <p class="story-layer__text">{{ props.item.missed_text }}</p>
        </section>
        <section class="story-layer story-layer--love">
          <p class="story-layer__label">{{ props.item.love_title }}</p>
          <p class="story-layer__text">{{ props.item.love_text }}</p>
        </section>
      </div>

      <ul class="item-story__details">
        <li v-for="detail in props.item.details" :key="detail.label">
          <strong>{{ detail.label }}</strong>
          <span>{{ detail.text }}</span>
        </li>
      </ul>

      <footer class="item-story__reflection">
        <p class="item-story__reflection-label">这次留下的修复痕迹 · {{ props.repairStyle }}</p>
        <p>{{ props.item.repair_reflection[props.repairStyle] }}</p>
      </footer>
    </template>

    <template v-else>
      <p class="item-story__order">{{ props.item.order }}</p>
      <h3 class="item-story__title">还有一件旧物，没被完整听完</h3>
      <p class="item-story__locked-text">
        当所有散落的声音回到原位，这里会记下它曾经相信的版本、漏听的后半句，以及爱真正藏身的地方。
      </p>
    </template>
  </article>
</template>

<style scoped>
.item-story {
  display: grid;
  gap: var(--space-5);
  padding: clamp(var(--space-5), 4vw, var(--space-7));
  border: 1px solid #c9a66b;
  border-radius: var(--radius-lg);
  background:
    linear-gradient(135deg, rgb(255 253 248 / 96%), rgb(246 239 227 / 96%)),
    #fffdf8;
  color: #27231e;
  box-shadow: 0 18px 46px rgb(74 54 27 / 10%);
}

.item-story--locked {
  border-style: dashed;
  border-color: var(--color-reality-border);
  background: transparent;
  box-shadow: none;
  color: var(--color-text-secondary);
}

.item-story__header {
  display: grid;
  grid-template-columns: minmax(0, 0.85fr) minmax(0, 1.15fr);
  gap: var(--space-5);
  align-items: end;
}

.item-story__order,
.story-layer__label,
.item-story__reflection-label {
  margin: 0;
  color: #8a642e;
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.14em;
}

.item-story__title {
  margin: var(--space-1) 0 var(--space-2);
  font-family: var(--font-serif);
  font-size: clamp(26px, 3.2vw, 38px);
  letter-spacing: 0.04em;
}

.item-story__object,
.item-story__subtitle,
.item-story__locked-text {
  margin: 0;
  color: #655b4d;
  font-family: var(--font-serif);
  line-height: 1.85;
}

.item-story__subtitle {
  font-size: var(--font-size-lg);
}

.item-story__sections {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--space-3);
}

.story-layer {
  display: grid;
  gap: var(--space-3);
  padding: var(--space-4);
  border: 1px solid rgb(111 84 45 / 16%);
  border-radius: var(--radius-md);
  background: rgb(255 255 255 / 54%);
}

.story-layer--believed {
  border-top: 3px solid #8c9db4;
}

.story-layer--missed {
  border-top: 3px solid #3c8d84;
}

.story-layer--love {
  border-top: 3px solid #c58a35;
  background: rgb(255 248 231 / 78%);
}

.story-layer__text {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  line-height: 1.9;
}

.item-story__details {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--space-3);
  margin: 0;
  padding: 0;
  list-style: none;
}

.item-story__details li {
  display: grid;
  gap: var(--space-2);
  padding-top: var(--space-3);
  border-top: 1px dashed rgb(111 84 45 / 28%);
  font-family: var(--font-serif);
  font-size: var(--font-size-sm);
  line-height: 1.8;
}

.item-story__details strong {
  color: #7c5929;
  font-family: var(--font-sans);
  letter-spacing: 0.08em;
}

.item-story__reflection {
  padding: var(--space-4);
  border-left: 3px solid #c58a35;
  border-radius: var(--radius-md);
  background: rgb(197 138 53 / 10%);
}

.item-story__reflection p:last-child {
  margin: var(--space-2) 0 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.85;
}

@media (max-width: 800px) {
  .item-story__header,
  .item-story__sections,
  .item-story__details {
    grid-template-columns: 1fr;
  }
}
</style>
