<script setup lang="ts">
import { computed } from 'vue'
import charLinGuoping from '@assets/images/char/char_lin_guoping.webp'
import charLinXiaoman from '@assets/images/char/char_lin_xiaoman.webp'
import charLinXiaomanChild from '@assets/images/char/char_lin_xiaoman_child.webp'
import charStationStaff from '@assets/images/char/char_station_staff.webp'

const props = defineProps<{
  sceneId: string
  /** 当前 dialogue 节点的说话人；非对话节点为 null（配角淡出） */
  speaker: string | null
}>()

/**
 * 配角立绘解析（02 视觉规范：林国平、林小满、站务员）。
 * 小满按场景分童年/成年：A 线是十五年前校门口记忆（memory 层），
 * 其余场景均为现在时的成年小满。
 */
function resolveGuestSprite(sceneId: string, speaker: string): string | null {
  if (speaker === '林国平') {
    return charLinGuoping
  }
  if (speaker === '站务员') {
    return charStationStaff
  }
  if (speaker === '林小满') {
    return sceneId === 'scene_03_investigation_a' ? charLinXiaomanChild : charLinXiaoman
  }
  return null
}

const spriteSrc = computed(() =>
  props.speaker ? resolveGuestSprite(props.sceneId, props.speaker) : null,
)

const guestName = computed(() => {
  if (!props.speaker || !spriteSrc.value) {
    return ''
  }
  return props.sceneId === 'scene_03_investigation_a' && props.speaker === '林小满'
    ? '林小满（九岁）'
    : props.speaker
})
</script>

<template>
  <Transition name="guest-sprite">
    <img
      v-if="spriteSrc"
      :key="spriteSrc"
      class="guest-sprite"
      :src="spriteSrc"
      :alt="guestName"
      draggable="false"
    />
  </Transition>
</template>

<style scoped>
.guest-sprite {
  position: absolute;
  bottom: 0;
  left: var(--space-2);
  z-index: 0;
  height: min(52vh, 450px);
  height: min(52dvh, 450px, 72vw);
  width: auto;
  max-height: none;
  image-rendering: auto;
  object-fit: contain;
  object-position: center bottom;
  pointer-events: none;
  user-select: none;
  /* 与主立绘一致：保持 100% 不透明，仅用亮度区分对白焦点。 */
  filter: brightness(0.88) saturate(0.96) drop-shadow(0 16px 24px rgb(0 0 0 / 26%));
  opacity: 1;
  transition:
    filter 0.45s ease,
    opacity 0.45s ease;
}

.guest-sprite-enter-active,
.guest-sprite-leave-active {
  transition:
    opacity 0.5s ease,
    transform 0.5s ease;
}

.guest-sprite-enter-from,
.guest-sprite-leave-to {
  opacity: 0 !important;
  transform: translateY(14px);
}

@media (prefers-reduced-motion: reduce) {
  .guest-sprite-enter-active,
  .guest-sprite-leave-active {
    transition: opacity 0.2s ease;
  }

  .guest-sprite-enter-from,
  .guest-sprite-leave-to {
    transform: none;
  }
}
</style>
