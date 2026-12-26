<script setup lang="ts">
import objUmbrellaBroken from '@assets/images/obj/obj_umbrella_broken.webp'

const props = defineProps<{
  visible: boolean
}>()
</script>

<template>
  <Transition name="evidence">
    <div v-if="props.visible" class="umbrella-evidence" role="img" aria-label="证物：旧伞断骨状态">
      <span class="umbrella-evidence__tag" aria-hidden="true">证物</span>
      <img
        class="umbrella-evidence__img"
        :src="objUmbrellaBroken"
        alt=""
        draggable="false"
      />
    </div>
  </Transition>
</template>

<style scoped>
.umbrella-evidence {
  position: absolute;
  bottom: 0;
  left: calc(var(--space-2) + 8px);
  z-index: 0;
  pointer-events: none;
  user-select: none;
}

.umbrella-evidence__tag {
  position: absolute;
  top: -10px;
  left: var(--space-3);
  z-index: 1;
  padding: 1px var(--space-2);
  border: 1px solid var(--scene-accent);
  border-radius: 999px;
  background: rgb(10 13 20 / 42%);
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: 11px;
  letter-spacing: 0.24em;
}

.umbrella-evidence__img {
  height: 170px;
  width: auto;
  image-rendering: auto;
  object-fit: contain;
  opacity: 1;
  filter: brightness(0.94) drop-shadow(0 10px 18px rgb(0 0 0 / 24%));
}

.evidence-enter-active,
.evidence-leave-active {
  transition:
    opacity 0.5s ease,
    transform 0.5s ease;
}

.evidence-enter-from,
.evidence-leave-to {
  opacity: 0 !important;
  transform: translateY(10px);
}

@media (prefers-reduced-motion: reduce) {
  .evidence-enter-active,
  .evidence-leave-active {
    transition: opacity 0.2s ease;
  }

  .evidence-enter-from,
  .evidence-leave-to {
    transform: none;
  }
}
</style>
