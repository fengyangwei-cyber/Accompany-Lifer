<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import type { HistoryEntry } from '@/stores/dialogueHistory'

const props = defineProps<{
  open: boolean
  sceneTitle?: string
  entries: readonly HistoryEntry[]
}>()

const emit = defineEmits<{
  close: []
}>()

const panelRef = ref<HTMLElement | null>(null)
const listRef = ref<HTMLElement | null>(null)

/** 打开时滚到最新一条并接管焦点；关闭后焦点由 header 按钮自然回收 */
watch(
  () => props.open,
  async (open) => {
    if (!open) {
      return
    }
    await nextTick()
    if (listRef.value) {
      listRef.value.scrollTop = listRef.value.scrollHeight
    }
    panelRef.value?.focus({ preventScroll: true })
  },
)
</script>

<template>
  <Teleport to="body">
    <Transition name="history">
      <div
        v-if="open"
        class="dialogue-history"
        role="presentation"
        @click.self="emit('close')"
      >
        <section
          ref="panelRef"
          class="dialogue-history__panel"
          role="dialog"
          aria-modal="true"
          aria-labelledby="dialogue-history-title"
          tabindex="-1"
        >
          <header class="dialogue-history__header">
            <div class="dialogue-history__heading">
              <p class="dialogue-history__eyebrow">本场回看</p>
              <h2 id="dialogue-history-title" class="dialogue-history__title">对话历史</h2>
              <p v-if="sceneTitle" class="dialogue-history__scene">{{ sceneTitle }}</p>
            </div>
            <button
              type="button"
              class="dialogue-history__close"
              aria-label="关闭对话历史"
              @click="emit('close')"
            >
              <svg
                viewBox="0 0 24 24"
                width="18"
                height="18"
                fill="none"
                stroke="currentColor"
                stroke-width="2"
                stroke-linecap="round"
                aria-hidden="true"
              >
                <path d="M6 6l12 12M18 6L6 18" />
              </svg>
            </button>
          </header>

          <div ref="listRef" class="dialogue-history__body">
            <ol v-if="entries.length > 0" class="dialogue-history__list">
              <li
                v-for="entry in entries"
                :key="entry.key"
                class="history-entry"
                :class="[`history-entry--${entry.tone}`, `history-entry--${entry.kind}`]"
              >
                <div class="history-entry__meta">
                  <span class="history-entry__speaker">{{ entry.speaker }}</span>
                </div>
                <div class="history-entry__body">
                  <p v-if="entry.direction" class="history-entry__direction">
                    {{ entry.direction }}
                  </p>
                  <p class="history-entry__text">{{ entry.text }}</p>
                </div>
              </li>
            </ol>

            <div v-else class="dialogue-history__empty">
              <p class="dialogue-history__empty-title">这一场还没有留下对白</p>
              <p class="dialogue-history__empty-hint">往下推进剧情，说过的话会记在这里。</p>
            </div>
          </div>

          <footer class="dialogue-history__footer">
            <span class="dialogue-history__footnote">从进入本场开始记录</span>
            <span class="dialogue-history__keys">
              <kbd>H</kbd> 开关 · <kbd>Esc</kbd> 关闭
            </span>
          </footer>
        </section>
      </div>
    </Transition>
  </Teleport>
</template>

<style scoped>
.dialogue-history {
  position: fixed;
  inset: 0;
  z-index: 80;
  display: grid;
  place-items: center;
  padding: 16px;
  background: rgb(4 6 11 / 66%);
  backdrop-filter: blur(4px);
}

.dialogue-history__panel {
  display: flex;
  flex-direction: column;
  width: min(560px, calc(100vw - 32px));
  height: auto;
  max-height: min(78vh, 720px);
  overflow: hidden;
  border: 1px solid rgb(255 255 255 / 14%);
  border-radius: 20px;
  background:
    radial-gradient(
      ellipse at 0% 0%,
      rgb(169 198 239 / 12%) 0%,
      transparent 46%
    ),
    linear-gradient(165deg, rgb(24 32 48 / 98%), rgb(9 12 20 / 98%));
  box-shadow:
    0 32px 80px rgb(0 0 0 / 62%),
    inset 0 1px 0 rgb(255 255 255 / 8%);
  color: #ece7da;
  outline: none;
}

.dialogue-history__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  padding: 22px 24px 16px;
  border-bottom: 1px solid rgb(255 255 255 / 9%);
}

.dialogue-history__eyebrow {
  margin: 0 0 6px;
  color: #a9c6ef;
  font-family: var(--font-sans);
  font-size: 12px;
  letter-spacing: 0.24em;
}

.dialogue-history__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: 24px;
  font-weight: 500;
  letter-spacing: 0.08em;
}

.dialogue-history__scene {
  margin: 6px 0 0;
  color: rgb(236 231 220 / 60%);
  font-family: var(--font-sans);
  font-size: 14px;
  letter-spacing: 0.04em;
}

.dialogue-history__close {
  display: inline-flex;
  flex: none;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  padding: 0;
  border: 1px solid rgb(255 255 255 / 16%);
  border-radius: 12px;
  background: rgb(255 255 255 / 5%);
  color: #e8e6de;
  cursor: pointer;
  transition:
    border-color 0.2s ease,
    background-color 0.2s ease;
}

.dialogue-history__close:hover {
  border-color: #a9c6ef;
  background: rgb(169 198 239 / 10%);
}

.dialogue-history__close:focus-visible {
  outline: 2px solid #a9c6ef;
  outline-offset: 2px;
}

.dialogue-history__body {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  overscroll-behavior: contain;
  padding: 18px 24px 8px;
  scrollbar-width: thin;
  scrollbar-color: rgb(196 211 232 / 35%) transparent;
}

.dialogue-history__list {
  display: grid;
  gap: 16px;
  margin: 0;
  padding: 0;
  list-style: none;
}

.history-entry {
  --tone: rgb(236 231 220 / 72%);
  display: grid;
  grid-template-columns: 108px minmax(0, 1fr);
  gap: 14px;
  align-items: start;
  padding-bottom: 16px;
  border-bottom: 1px solid rgb(255 255 255 / 6%);
}

.history-entry:last-child {
  border-bottom: none;
  padding-bottom: 8px;
}

.history-entry--aqing {
  --tone: #b9d2ff;
}

.history-entry--guest {
  --tone: #7fe0d2;
}

.history-entry--steward {
  --tone: #ffdfa6;
}

.history-entry--fragment {
  --tone: #a9b6c9;
}

.history-entry--neutral {
  --tone: rgb(236 231 220 / 66%);
}

.history-entry--choice {
  --tone: #ffdfa6;
}

.history-entry__meta {
  display: flex;
  align-items: flex-start;
  justify-content: flex-end;
  padding-top: 2px;
  text-align: right;
}

.history-entry__speaker {
  color: var(--tone);
  font-family: var(--font-sans);
  font-size: 14px;
  font-weight: 600;
  line-height: 1.6;
  letter-spacing: 0.06em;
}

.history-entry__body {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.history-entry__direction {
  margin: 0;
  color: rgb(232 236 245 / 56%);
  font-family: var(--font-sans);
  font-size: 14px;
  line-height: 1.6;
}

.history-entry__text {
  margin: 0;
  color: #f1ece1;
  font-family: var(--font-serif);
  font-size: 16px;
  line-height: 1.9;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.history-entry--neutral .history-entry__text {
  color: #e4dfd3;
}

.history-entry--fragment .history-entry__text {
  color: rgb(200 212 230 / 82%);
  font-style: italic;
  letter-spacing: 0.06em;
}

.history-entry--choice .history-entry__text {
  padding: 8px 12px;
  border-left: 2px solid rgb(255 223 166 / 55%);
  border-radius: 0 8px 8px 0;
  background: rgb(255 223 166 / 8%);
  color: #ffe9c4;
}

.dialogue-history__empty {
  display: grid;
  place-content: center;
  justify-items: center;
  min-height: 220px;
  text-align: center;
}

.dialogue-history__empty-title {
  margin: 0;
  color: #e8e3d7;
  font-family: var(--font-serif);
  font-size: 18px;
  letter-spacing: 0.06em;
}

.dialogue-history__empty-hint {
  margin: 8px 0 0;
  color: rgb(236 231 220 / 56%);
  font-family: var(--font-sans);
  font-size: 14px;
}

.dialogue-history__footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 24px 16px;
  border-top: 1px solid rgb(255 255 255 / 8%);
  color: rgb(232 230 222 / 60%);
  font-family: var(--font-sans);
  font-size: 14px;
  letter-spacing: 0.04em;
}

.dialogue-history__keys {
  white-space: nowrap;
}

.dialogue-history__footer kbd {
  display: inline-block;
  padding: 1px 6px;
  border: 1px solid rgb(255 255 255 / 20%);
  border-radius: 4px;
  color: #d8d5cc;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 1.4;
}

.history-enter-active,
.history-leave-active {
  transition: opacity 0.22s ease;
}

.history-enter-active .dialogue-history__panel,
.history-leave-active .dialogue-history__panel {
  transition:
    transform 0.22s ease,
    opacity 0.22s ease;
}

.history-enter-from,
.history-leave-to {
  opacity: 0;
}

.history-enter-from .dialogue-history__panel,
.history-leave-to .dialogue-history__panel {
  opacity: 0;
  transform: translateY(10px) scale(0.985);
}

@media (max-width: 640px) {
  .dialogue-history {
    padding: 10px;
  }

  .dialogue-history__panel {
    width: 100%;
    height: auto;
    max-height: 82vh;
  }

  .dialogue-history__header {
    padding: 18px 18px 14px;
  }

  .dialogue-history__title {
    font-size: 21px;
  }

  .dialogue-history__body {
    padding: 14px 18px 6px;
  }

  .history-entry {
    grid-template-columns: minmax(0, 1fr);
    gap: 6px;
    padding-bottom: 14px;
  }

  .history-entry__meta {
    align-items: baseline;
    justify-content: flex-start;
    padding-top: 0;
    text-align: left;
  }

  .history-entry__text {
    font-size: 16px;
    line-height: 1.8;
  }

  .dialogue-history__footer {
    padding: 10px 18px 14px;
  }

  .dialogue-history__footnote {
    display: none;
  }

  .dialogue-history__keys {
    margin-left: auto;
  }
}

@media (prefers-reduced-motion: reduce) {
  .history-enter-active,
  .history-leave-active,
  .history-enter-active .dialogue-history__panel,
  .history-leave-active .dialogue-history__panel {
    transition: none;
  }
}
</style>
