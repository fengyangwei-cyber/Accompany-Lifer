<script setup lang="ts">
const emit = defineEmits<{ leaving: []; cleared: [] }>()

defineProps<{
  show: boolean
  time?: string
  location?: string
}>()
</script>

<template>
  <Transition name="scene-intro" @before-leave="emit('leaving')" @after-leave="emit('cleared')">
    <div v-if="show" class="scene-intro" aria-hidden="true">
      <div class="scene-intro__inner">
        <p v-if="time" class="scene-intro__time">{{ time }}</p>
        <span class="scene-intro__rule"></span>
        <p v-if="location" class="scene-intro__location">{{ location }}</p>
      </div>
    </div>
  </Transition>
</template>

<style scoped>
.scene-intro {
  position: fixed;
  inset: 0;
  z-index: 40;
  display: grid;
  place-items: center;
  background: #05060a;
  pointer-events: none;
}

.scene-intro__inner {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--space-3);
}

.scene-intro__time {
  margin: 0;
  color: #f5f7fa;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.3em;
}

.scene-intro__rule {
  width: 64px;
  height: 1px;
  background: rgb(245 247 250 / 34%);
}

.scene-intro__location {
  margin: 0;
  color: rgb(245 247 250 / 62%);
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
  letter-spacing: 0.22em;
}

.scene-intro-enter-active {
  transition: opacity 0.7s ease;
}

.scene-intro-leave-active {
  transition: opacity 1.1s ease;
}

.scene-intro-enter-from,
.scene-intro-leave-to {
  opacity: 0;
}
</style>
