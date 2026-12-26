<script setup lang="ts">
import { RouterLink, useRoute } from 'vue-router'

const route = useRoute()
</script>

<template>
  <main class="placeholder">
    <section class="placeholder__card">
      <p class="placeholder__crumb">万物告白事务所 · 界面骨架</p>
      <h1 class="placeholder__title">{{ route.meta.title }}</h1>
      <p class="placeholder__purpose">{{ route.meta.purpose }}</p>
      <p class="placeholder__status">此界面尚未实现，等待叙事引擎与内容数据接入。</p>
      <RouterLink class="placeholder__back" to="/">返回标题页</RouterLink>
    </section>
  </main>
</template>

<style scoped>
.placeholder {
  min-height: 100vh;
  display: grid;
  place-items: center;
  padding: var(--space-6) var(--space-4);
}

.placeholder__card {
  width: min(640px, 100%);
  padding: var(--space-6);
  border: 1px solid var(--color-reality-border);
  border-radius: var(--radius-lg);
  background: rgb(255 255 255 / 55%);
}

.placeholder__crumb {
  margin: 0 0 var(--space-3);
  color: var(--color-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.12em;
}

.placeholder__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
}

.placeholder__purpose {
  margin: var(--space-3) 0 0;
  color: var(--color-reality-text);
}

.placeholder__status {
  margin: var(--space-2) 0 0;
  color: var(--color-text-secondary);
}

.placeholder__back {
  display: inline-block;
  margin-top: var(--space-5);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}
</style>
