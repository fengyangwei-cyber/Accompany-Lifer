<script setup lang="ts">
import { computed } from 'vue'
import charAqingDefault from '@assets/images/char/char_aqing_default.webp'
import charAqingNervous from '@assets/images/char/char_aqing_nervous.webp'
import charAqingShaken from '@assets/images/char/char_aqing_shaken.webp'
import charAqingStraighten from '@assets/images/char/char_aqing_straighten.webp'
import charAqingEnding3 from '@assets/images/char/char_aqing_ending3.webp'

const props = defineProps<{
  visible: boolean
  /** 该角色是否正在说话：说话时立绘提亮聚焦，否则轻微退后 */
  speaking?: boolean
  /** 阿倾当前情绪差分（取自剧本 dialogue 节点 emotion 字段） */
  emotion?: string
}>()

// 剧本 emotion 值 -> 差分立绘（02 视觉规范五档：默认/紧张辩解/动摇沉默/站直又歪回去/结局三）
const EMOTION_SPRITES: Record<string, string> = {
  笃定: charAqingDefault,
  紧张辩解: charAqingNervous,
  动摇: charAqingShaken,
  动摇沉默: charAqingShaken,
  站直又歪回去: charAqingStraighten,
  结局三: charAqingEnding3,
}

const spriteSrc = computed(() => {
  const key = props.emotion ?? ''
  return EMOTION_SPRITES[key] ?? charAqingDefault
})
</script>

<template>
  <Transition name="sprite">
    <img
      v-if="props.visible"
      class="character-sprite"
      :class="{ 'character-sprite--speaking': props.speaking }"
      :src="spriteSrc"
      alt="阿倾"
      draggable="false"
    />
  </Transition>
</template>

<style scoped>
.character-sprite {
  position: absolute;
  bottom: 0;
  right: var(--space-2);
  z-index: 0;
  /* 底部让位于贴底对话框，主要露出头肩与持伞手势，避免全身被硬切断 */
  height: min(54vh, 470px);
  height: min(54dvh, 470px, 72vw);
  width: auto;
  max-height: none;
  image-rendering: auto;
  object-fit: contain;
  object-position: center bottom;
  pointer-events: none;
  user-select: none;
  /*
   * 非说话状态只压暗，不降低整张立绘的透明度。
   * opacity < 1 会让背景雨纹和家具纹理透进人物皮肤与衣服，在 DPR 较高的屏幕上像脏像素。
   */
  filter: brightness(0.88) saturate(0.96) drop-shadow(0 18px 28px rgb(0 0 0 / 28%));
  opacity: 1;
  /* 剧本设定：身体始终微微向一侧倾斜，像被风吹歪又强行站稳的伞。
     入场先短暂"摆正"再歪回去，呼应第一场"倒着进门"。 */
  transform: rotate(-1.6deg);
  animation:
    sprite-enter 1.7s ease-out both,
    sprite-sway 5.2s ease-in-out 1.7s infinite;
  transition:
    filter 0.45s ease,
    opacity 0.45s ease;
}

.character-sprite--speaking {
  filter: brightness(1.03) saturate(1.02) drop-shadow(0 22px 34px rgb(0 0 0 / 36%));
  opacity: 1;
}

/* 入场：从门侧滑入，先站直，再歪回去 */
@keyframes sprite-enter {
  0% {
    opacity: 0;
    transform: translateX(72px) rotate(0.4deg);
  }

  55% {
    opacity: 1;
    transform: translateX(0) rotate(0.6deg);
  }

  100% {
    opacity: 1;
    transform: translateX(0) rotate(-1.6deg);
  }
}

@keyframes sprite-sway {
  0%,
  100% {
    transform: rotate(-1.6deg) translateY(0);
  }

  50% {
    transform: rotate(-2deg) translateY(-6px);
  }
}

.sprite-enter-active,
.sprite-leave-active {
  transition:
    opacity 0.5s ease,
    transform 0.5s ease;
}

.sprite-enter-from,
.sprite-leave-to {
  opacity: 0 !important;
  transform: rotate(-1.6deg) translateY(12px);
}

@media (prefers-reduced-motion: reduce) {
  .character-sprite {
    animation: none;
    transform: rotate(-1.6deg);
  }
}
</style>
