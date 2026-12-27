<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import type {
  DialogueNode,
  MemoryNode,
  NarrationNode,
} from '@/systems/narrative/sceneLoader'
import {
  hasVoiceover,
  playVoiceover,
  setVoiceoverVolume,
  stopVoiceover,
} from '@/systems/audio/voiceoverPlayer'
import { useSettingsStore } from '@/stores/settings'

const props = defineProps<{
  node: DialogueNode | NarrationNode | MemoryNode
  /** 当前世界层，用于声音碎片等演出判定 */
  layer?: string
  voiceBlocked?: boolean
}>()

const emit = defineEmits<{
  advance: []
}>()

const settings = useSettingsStore()

const variant = computed(() => {
  if (props.node.type === 'dialogue') {
    return 'dialogue'
  }
  if (props.node.type === 'memory') {
    return 'memory'
  }
  return props.node.variant
})

/** 剧本标记为"声音碎片"的台词（direction 含"声音碎片"）：无名牌、歪斜、冷蓝 */
const isFragment = computed(() => {
  if (props.node.type !== 'dialogue') {
    return false
  }
  return Boolean(props.node.direction?.includes('声音碎片'))
})

const speakerClass = computed(() => {
  if (props.node.type !== 'dialogue') {
    return ''
  }
  if (props.node.displayName) return 'dialogue-box__speaker--guest'
  if (props.node.speaker === '阿倾') {
    return 'dialogue-box__speaker--aqing'
  }
  if (props.node.speaker === '主理人') {
    return 'dialogue-box__speaker--steward'
  }
  return 'dialogue-box__speaker--guest'
})

/**
 * 说话人色系：驱动名牌、左光晕、顶边细线与底部收束线。
 * 与对话历史面板共用同一套分色（阿倾蓝 / 配角青 / 主理人暖金 / 旁白米灰）。
 */
const toneClass = computed(() => {
  if (props.node.type === 'dialogue') {
    if (isFragment.value) return 'dialogue-box--tone-fragment'
    if (props.node.displayName) return 'dialogue-box--tone-guest'
    if (props.node.speaker === '阿倾') return 'dialogue-box--tone-aqing'
    if (props.node.speaker === '主理人') return 'dialogue-box--tone-steward'
    return 'dialogue-box--tone-guest'
  }
  if (props.node.type === 'narration' && (props.node.variant === 'card' || props.node.variant === 'prop')) {
    return 'dialogue-box--tone-steward'
  }
  return 'dialogue-box--tone-neutral'
})

/** 只有正常对白挂悬浮名牌（压在对话框上沿），旁白与碎片保持内嵌排布 */
const tabbed = computed(() => variant.value === 'dialogue' && !isFragment.value)

/** 对白右上的引号水印，给大块留白一点纸面呼吸感 */
const showQuote = computed(() => variant.value === 'dialogue' && !isFragment.value)

/** 需要打字机逐字呈现的文本；card（委托卡）多行直接整卡显示 */
const fullText = computed(() => {
  const node = props.node
  if (node.type === 'narration' && node.variant === 'card') {
    return ''
  }
  if (node.type === 'narration') {
    const lines = [node.text ?? '', ...(node.lines ?? [])].filter(Boolean)
    return lines.join('\n')
  }
  return node.text
})

const displayedText = ref('')
const typing = ref(false)
const voiced = ref(false)
const TYPING_INTERVAL_MS = 28

let timer: ReturnType<typeof setInterval> | null = null

function clearTimer() {
  if (timer) {
    clearInterval(timer)
    timer = null
  }
}

function finishTyping() {
  clearTimer()
  displayedText.value = fullText.value
  typing.value = false
}

function startTyping() {
  clearTimer()
  const text = fullText.value
  if (!text) {
    displayedText.value = ''
    typing.value = false
    return
  }
  const reducedMotion =
    typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
  if (reducedMotion) {
    displayedText.value = text
    typing.value = false
    return
  }
  displayedText.value = ''
  typing.value = true
  let index = 0
  timer = setInterval(() => {
    index += 1
    displayedText.value = text.slice(0, index)
    if (index >= text.length) {
      finishTyping()
    }
  }, TYPING_INTERVAL_MS)
}

/** 供父级（键盘/舞台点击）在两段式推进中调用：跳过打字 */
function skipTyping(): boolean {
  if (!typing.value) {
    return false
  }
  finishTyping()
  return true
}

defineExpose({ skipTyping })

watch(
  [() => props.node, fullText],
  ([node], _, onCleanup) => {
    stopVoiceover()
    voiced.value = node.type === 'dialogue' && hasVoiceover(node.id) &&
      settings.voiceEnabled && !settings.muted && settings.voiceVolume > 0
    if (!voiced.value) {
      startTyping()
      return
    }

    // 本地音频可能立即播放。先绘制整句，幕间遮罩退场后再给浏览器一帧绘制时间。
    finishTyping()
    let frame = 0
    let cancelled = false
    const stopWaiting = watch(
      () => [props.voiceBlocked, settings.muted, settings.voiceEnabled, settings.voiceVolume] as const,
      ([blocked, muted, enabled, volume]) => {
        if (muted || !enabled || volume <= 0) cancelled = true
        if (blocked || cancelled || frame) return
        frame = requestAnimationFrame(() => {
          frame = requestAnimationFrame(() => {
            frame = 0
            if (cancelled || props.voiceBlocked) return
            cancelled = true
            playVoiceover(node.id, settings.voiceVolume)
          })
        })
      },
      { immediate: true },
    )
    onCleanup(() => {
      cancelled = true
      stopWaiting()
      if (frame) cancelAnimationFrame(frame)
    })
  },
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
)

onBeforeUnmount(() => {
  clearTimer()
  stopVoiceover()
})

function handleClick() {
  if (typing.value) {
    finishTyping()
    return
  }
  emit('advance')
}
</script>

<template>
  <div
    class="dialogue-box"
    :data-typing="typing"
    :class="[
      `dialogue-box--${variant}`,
      toneClass,
      {
        'dialogue-box--card': variant === 'card',
        'dialogue-box--fragment': isFragment,
        'dialogue-box--prop': variant === 'prop',
        'dialogue-box--tabbed': tabbed,
      },
    ]"
    role="button"
    tabindex="0"
    @click.stop="handleClick"
    @keydown.enter.prevent="!$event.repeat && handleClick()"
    @keydown.space.prevent="!$event.repeat && handleClick()"
  >
    <span v-if="showQuote" class="dialogue-box__quote" aria-hidden="true">“</span>

    <p
      v-if="node.type === 'dialogue' && !isFragment"
      class="dialogue-box__speaker"
      :class="speakerClass"
    >
      <span v-if="node.speaker === '鲸鲸'" class="jingjing-badge" aria-hidden="true"></span>
      <span v-else class="dialogue-box__speaker-dot" aria-hidden="true"></span>
      <span class="dialogue-box__speaker-name">{{ node.displayName ?? node.speaker }}</span>
    </p>

    <span v-if="variant === 'prop'" class="dialogue-box__prop-tag" aria-hidden="true">证物</span>

    <div :key="node.id" class="dialogue-box__content" :class="{ 'dialogue-box__content--voiced': voiced }">
      <template v-if="node.type === 'dialogue' && !isFragment">
        <p v-if="node.direction" class="dialogue-box__direction">{{ node.direction }}</p>
        <p class="dialogue-box__text dialogue-box__text--line">{{ displayedText }}</p>
      </template>

      <template v-else-if="node.type === 'dialogue' && isFragment">
        <p class="dialogue-box__speaker dialogue-box__speaker--fragment">
          <span class="dialogue-box__speaker-name">声音碎片 · {{ node.speaker }}</span>
        </p>
        <p class="dialogue-box__text dialogue-box__text--fragment">{{ displayedText }}</p>
      </template>

      <template v-else-if="node.type === 'narration' && node.variant === 'card'">
        <p class="dialogue-box__card-title">{{ node.title }}</p>
        <ul class="dialogue-box__card-lines">
          <li v-for="(line, index) in node.lines ?? []" :key="index">{{ line }}</li>
        </ul>
        <p v-if="node.text" class="dialogue-box__text">{{ node.text }}</p>
      </template>

      <template v-else-if="node.type === 'narration' && node.variant === 'prop'">
        <p v-if="node.title" class="dialogue-box__speaker dialogue-box__speaker--steward">
          <span class="dialogue-box__speaker-name">{{ node.title }}</span>
        </p>
        <p class="dialogue-box__text dialogue-box__text--prop">{{ displayedText }}</p>
      </template>

      <template v-else-if="node.type !== 'dialogue'">
        <p v-if="node.title" class="dialogue-box__speaker dialogue-box__speaker--steward">
          <span class="dialogue-box__speaker-name">{{ node.title }}</span>
        </p>
        <p class="dialogue-box__text">{{ displayedText }}</p>
      </template>
    </div>

    <div class="dialogue-box__footer">
      <span class="dialogue-box__rule" aria-hidden="true"></span>
      <p class="dialogue-box__hint">
        <span class="dialogue-box__keys">Enter / 空格 · </span>
        <span class="dialogue-box__hint-text">{{ typing ? '点击跳过逐字显示' : '点击继续' }}</span>
        <svg
          class="dialogue-box__chevron"
          viewBox="0 0 24 24"
          width="14"
          height="14"
          fill="none"
          stroke="currentColor"
          stroke-width="2.4"
          stroke-linecap="round"
          stroke-linejoin="round"
          aria-hidden="true"
        >
          <path d="M9 6l6 6-6 6" />
        </svg>
      </p>
    </div>
  </div>
</template>

<style scoped>
.dialogue-box {
  /* 说话人色系，由 tone 类覆盖；默认米灰（旁白） */
  --speaker: #c9c2b4;
  position: relative;
  display: flex;
  flex-direction: column;
  flex: none;
  overflow-wrap: anywhere;
  min-height: 188px;
  padding: 24px clamp(var(--space-5), 3vw, var(--space-7)) 16px;
  border: 1px solid rgb(255 255 255 / 13%);
  border-top-color: rgb(255 255 255 / 20%);
  border-radius: 20px;
  background:
    radial-gradient(
      120% 150% at 0% 0%,
      color-mix(in srgb, var(--speaker) 15%, transparent) 0%,
      transparent 52%
    ),
    linear-gradient(180deg, rgb(23 30 46 / 90%) 0%, rgb(11 15 24 / 93%) 100%);
  backdrop-filter: blur(16px) saturate(1.08);
  color: var(--scene-text);
  box-shadow:
    0 26px 64px rgb(0 0 0 / 54%),
    inset 0 1px 0 rgb(255 255 255 / 8%);
  cursor: pointer;
  outline: none;
  transition:
    border-color 0.2s ease,
    box-shadow 0.2s ease;
}

/* 顶边一根随说话人变色的细高光，替代生硬的整圈亮边 */
.dialogue-box::before {
  content: '';
  position: absolute;
  top: -1px;
  right: 30px;
  left: 30px;
  height: 1px;
  background: linear-gradient(
    90deg,
    transparent 0%,
    color-mix(in srgb, var(--speaker) 75%, transparent) 22%,
    transparent 72%
  );
  opacity: 0.85;
  pointer-events: none;
}

.dialogue-box:hover {
  border-color: color-mix(in srgb, var(--speaker) 52%, rgb(255 255 255 / 18%));
  box-shadow:
    0 26px 64px rgb(0 0 0 / 54%),
    0 0 0 1px color-mix(in srgb, var(--speaker) 16%, transparent),
    inset 0 1px 0 rgb(255 255 255 / 10%);
}

.dialogue-box:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 3px;
}

/* ---- 说话人色系 ---- */
.dialogue-box--tone-aqing {
  --speaker: var(--scene-accent);
}

.dialogue-box--tone-guest {
  --speaker: var(--scene-guest);
}

.dialogue-box--tone-steward {
  --speaker: #ffdfa6;
}

.dialogue-box--tone-fragment {
  --speaker: #9fb0c8;
}

.dialogue-box--tone-neutral {
  --speaker: #c9c2b4;
}

/* 正常对白：给悬浮名牌留出上沿空间 */
.dialogue-box--tabbed {
  min-height: 196px;
  padding-top: 36px;
}

/* 引号水印：低对比衬线引号，压在大块留白右上 */
.dialogue-box__quote {
  position: absolute;
  top: 4px;
  right: 26px;
  color: var(--speaker);
  opacity: 0.16;
  font-family: Georgia, 'Times New Roman', var(--font-serif);
  font-size: 118px;
  font-weight: 700;
  line-height: 1;
  pointer-events: none;
  user-select: none;
}

/* ---- 说话人名牌 ---- */
.dialogue-box__speaker {
  display: inline-flex;
  align-items: center;
  align-self: flex-start;
  gap: 8px;
  max-width: 100%;
  margin: 0;
  padding: 5px 18px 5px 13px;
  border: 1px solid color-mix(in srgb, var(--speaker) 48%, rgb(255 255 255 / 12%));
  border-radius: 999px;
  background: linear-gradient(180deg, rgb(28 36 54 / 96%), rgb(13 17 27 / 96%));
  box-shadow:
    0 10px 24px rgb(0 0 0 / 48%),
    inset 0 1px 0 rgb(255 255 255 / 10%);
  backdrop-filter: blur(8px);
  color: var(--speaker);
  font-family: var(--font-sans);
  font-size: 15px;
  font-weight: 600;
  line-height: 1.45;
  letter-spacing: 0.16em;
}

.dialogue-box__speaker-dot {
  flex: none;
  width: 6px;
  height: 6px;
  background: var(--speaker);
  box-shadow: 0 0 10px color-mix(in srgb, var(--speaker) 75%, transparent);
  transform: rotate(45deg);
}

.dialogue-box__speaker-name {
  min-width: 0;
}

/* 名牌压在对话框上沿，像一枚别在口袋上的旧铜牌 */
.dialogue-box--tabbed .dialogue-box__speaker {
  position: absolute;
  top: -19px;
  left: 28px;
  z-index: 2;
}

.dialogue-box__speaker--aqing {
  border-color: color-mix(in srgb, var(--scene-accent) 62%, transparent);
  color: var(--scene-accent);
}

.dialogue-box__speaker--guest {
  border-color: color-mix(in srgb, var(--scene-guest) 58%, transparent);
  color: var(--scene-guest);
}

.dialogue-box__speaker--steward {
  border-color: rgb(255 213 147 / 50%);
  color: #ffdfa6;
}

.dialogue-box__speaker--fragment {
  padding: 4px 14px 4px 12px;
  border-style: dashed;
  border-color: color-mix(in srgb, var(--speaker) 42%, transparent);
  background: rgb(14 20 32 / 70%);
  box-shadow: none;
  color: var(--speaker);
  font-weight: 400;
  letter-spacing: 0.12em;
}

/* ---- 正文容器 ---- */
.dialogue-box__content {
  position: relative;
  z-index: 1;
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 9px;
  min-height: 0;
  animation: dialogue-content-in 0.34s ease both;
}

.dialogue-box__content--voiced {
  animation: none;
}

@keyframes dialogue-content-in {
  from {
    opacity: 0;
    transform: translateY(6px);
  }

  to {
    opacity: 1;
    transform: translateY(0);
  }
}

/* 演出指示（原剧本 stage direction）：弱化为名牌下方的低声提示，不与台词抢层级 */
.dialogue-box__direction {
  display: inline-flex;
  align-items: center;
  align-self: flex-start;
  margin: 0;
  padding-left: 10px;
  border-left: 2px solid color-mix(in srgb, var(--speaker) 58%, transparent);
  color: rgb(232 236 245 / 80%);
  font-family: var(--font-sans);
  font-size: 14px;
  line-height: 1.6;
  letter-spacing: 0.04em;
}

.dialogue-box__text {
  margin: 0;
  color: #f2ede2;
  font-family: var(--font-serif);
  font-size: var(--font-size-lg);
  line-height: 1.9;
  white-space: pre-wrap;
  text-shadow: 0 1px 12px rgb(0 0 0 / 35%);
}

.dialogue-box__text--line {
  min-height: 56px;
  margin-top: 2px;
  color: #f6f1e6;
  font-size: clamp(18px, 1.34vw, 20px);
  font-weight: 500;
  line-height: 1.9;
  letter-spacing: 0.015em;
}

/* 声音碎片：歪斜、冷调、无实感 */
.dialogue-box--fragment {
  border-style: dashed;
  border-color: color-mix(in srgb, var(--speaker) 34%, rgb(255 255 255 / 12%));
  background: color-mix(in srgb, var(--scene-surface) 58%, transparent);
}

.dialogue-box__text--fragment {
  min-height: 96px;
  margin-top: var(--space-3);
  color: rgb(200 212 230 / 86%);
  font-size: 21px;
  font-style: italic;
  letter-spacing: 0.14em;
  transform: skewX(-1.6deg);
  animation: fragment-drift 4s ease-in-out infinite;
}

@keyframes fragment-drift {
  0%,
  100% {
    opacity: 0.82;
    transform: skewX(-1.6deg) translateY(0);
  }

  50% {
    opacity: 0.95;
    transform: skewX(-2.2deg) translateY(-3px);
  }
}

/* 证物特写 */
.dialogue-box--prop {
  border-style: dashed;
  padding-top: 46px;
}

.dialogue-box__prop-tag {
  position: absolute;
  top: 14px;
  right: var(--space-5);
  z-index: 1;
  padding: 2px var(--space-3);
  border: 1px solid var(--speaker);
  border-radius: 999px;
  color: var(--speaker);
  font-family: var(--font-sans);
  font-size: 12px;
  letter-spacing: 0.3em;
}

.dialogue-box__text--prop {
  padding: var(--space-5) 0;
  color: var(--scene-text);
  font-size: var(--font-size-xl);
  letter-spacing: 0.08em;
  text-align: center;
}

/* 委托卡 */
.dialogue-box--card {
  border-style: solid;
  border-color: color-mix(in srgb, var(--speaker) 55%, transparent);
}

.dialogue-box__card-title {
  margin: 0;
  color: var(--speaker);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.18em;
}

.dialogue-box__card-lines {
  display: grid;
  gap: var(--space-2);
  margin: 0;
  padding: 0;
  list-style: none;
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
}

.dialogue-box__card-lines li:last-child {
  font-weight: 600;
}

/* ---- 底栏：收束细线 + 胶囊继续提示 ---- */
.dialogue-box__footer {
  position: relative;
  z-index: 1;
  display: flex;
  align-items: center;
  gap: 14px;
  margin-top: auto;
  padding-top: 12px;
}

.dialogue-box__rule {
  flex: 1;
  height: 1px;
  background: linear-gradient(
    90deg,
    color-mix(in srgb, var(--speaker) 50%, transparent) 0%,
    rgb(255 255 255 / 7%) 60%,
    transparent 100%
  );
}

.dialogue-box__hint {
  display: inline-flex;
  flex: none;
  align-items: center;
  gap: 6px;
  margin: 0;
  padding: 4px 10px 4px 14px;
  border: 1px solid rgb(255 255 255 / 11%);
  border-radius: 999px;
  background: rgb(255 255 255 / 5%);
  color: rgb(240 236 226 / 82%);
  font-family: var(--font-sans);
  font-size: 14px;
  line-height: 1.5;
  letter-spacing: 0.04em;
  white-space: nowrap;
  transition:
    border-color 0.2s ease,
    color 0.2s ease,
    background-color 0.2s ease;
}

.dialogue-box:hover .dialogue-box__hint {
  border-color: color-mix(in srgb, var(--speaker) 52%, transparent);
  background: color-mix(in srgb, var(--speaker) 10%, transparent);
  color: #f6f1e6;
}

.dialogue-box__keys {
  color: rgb(232 236 245 / 54%);
}

.dialogue-box__chevron {
  flex: none;
  animation: dialogue-chevron 1.6s ease-in-out infinite;
}

@keyframes dialogue-chevron {
  0%,
  100% {
    opacity: 0.55;
    transform: translateX(0);
  }

  50% {
    opacity: 1;
    transform: translateX(3px);
  }
}

@media (max-width: 600px), (max-height: 500px) {
  .dialogue-box {
    min-height: 0;
    padding: 16px 16px 12px;
    border-radius: 16px;
  }

  .dialogue-box--tabbed {
    min-height: 0;
    padding-top: 28px;
  }

  .dialogue-box--tabbed .dialogue-box__speaker {
    top: -15px;
    left: 16px;
    padding: 4px 14px 4px 10px;
    font-size: 14px;
  }

  .dialogue-box--prop {
    padding-top: 46px;
  }

  .dialogue-box__speaker {
    padding: 4px 14px 4px 10px;
    font-size: 15px;
  }

  .dialogue-box__direction {
    font-size: 14px;
  }

  .dialogue-box__content {
    gap: 7px;
  }

  .dialogue-box__text {
    min-height: 0;
    font-size: 17px;
    line-height: 1.75;
  }

  .dialogue-box__text--line {
    min-height: 0;
    font-size: 17px;
  }

  .dialogue-box__keys {
    display: none;
  }

  .dialogue-box__hint {
    padding: 4px 8px 4px 12px;
  }

  .dialogue-box__quote {
    top: 6px;
    right: 16px;
    font-size: 84px;
  }

  .dialogue-box__footer {
    padding-top: 8px;
  }
}

@media (prefers-reduced-motion: reduce) {
  .dialogue-box__content,
  .dialogue-box__chevron,
  .dialogue-box__text--fragment {
    animation: none;
  }
}
</style>
