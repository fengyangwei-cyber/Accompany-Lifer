<script setup lang="ts">
import { useRouter } from 'vue-router'

const router = useRouter()

function goBack() {
  const state = window.history.state as { back?: string } | null
  if (state?.back) {
    router.back()
  } else {
    void router.push('/')
  }
}
</script>

<template>
  <button type="button" class="back-button" @click="goBack">
    <svg
      class="back-button__icon"
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      stroke-width="2"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path d="M19 12H5" />
      <path d="M12 19l-7-7 7-7" />
    </svg>
    <span>返回</span>
  </button>
</template>

<style scoped>
.back-button {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 36px;
  padding: 0 14px;
  border: 1px solid rgb(255 255 255 / 26%);
  border-radius: var(--radius-md, 8px);
  background: rgb(10 13 20 / 46%);
  backdrop-filter: blur(6px);
  color: #e8e6de;
  font-family: var(--font-sans, sans-serif);
  font-size: 14px;
  white-space: nowrap;
  cursor: pointer;
  transition: border-color 0.2s ease;
}

.back-button:hover {
  border-color: var(--scene-accent, var(--color-accent, #1565c0));
}

.back-button:focus-visible {
  outline: 2px solid var(--scene-accent, var(--color-accent, #1565c0));
  outline-offset: 2px;
}
</style>
