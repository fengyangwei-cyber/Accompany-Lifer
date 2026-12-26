<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import bgOfficeNight from '@assets/images/bg/bg_office_night.webp'
import SettingsModal from '@/components/ui/SettingsModal.vue'
import { useAudioStore } from '@/stores/audio'
import { useGameStore } from '@/stores/game'

const game = useGameStore()
const audio = useAudioStore()
const router = useRouter()
const busy = ref(false)
const showSettings = ref(false)

onMounted(() => {
  game.refreshSaveInfo()
  audio.setBgm('title')
})

function unlockAudio() {
  audio.ensureStarted()
}

async function handleStart() {
  if (busy.value) {
    return
  }
  busy.value = true
  unlockAudio()
  try {
    await game.startNewGame()
    await router.push(game.screenRoute)
  } finally {
    busy.value = false
  }
}

async function handleContinue() {
  if (busy.value || !game.hasSave) {
    return
  }
  busy.value = true
  unlockAudio()
  try {
    const restored = await game.continueGame()
    if (restored) {
      await router.push(game.screenRoute)
    }
  } finally {
    busy.value = false
  }
}

function formatSavedAt(iso: string | null) {
  if (!iso) {
    return ''
  }
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return iso
  }
  return date.toLocaleString('zh-CN', {
    hour12: false,
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  })
}
</script>

<template>
  <main class="title-page" @pointerdown.once="unlockAudio">
    <img class="title-page__backdrop" :src="bgOfficeNight" alt="" draggable="false" />
    <div class="title-page__veil" aria-hidden="true"></div>
    <div class="title-page__rain title-page__rain--far" aria-hidden="true"></div>
    <div class="title-page__rain title-page__rain--near" aria-hidden="true"></div>

    <section class="title-shell">
      <div class="title-hero">
        <p class="title-hero__case"><span class="jingjing-badge" aria-hidden="true"></span>鲸鲸在场 · 第一案 · 雨夜营业中</p>
        <h1 class="title-hero__name">
          <span>万物告白</span>
          <span>事务所</span>
        </h1>
        <p class="title-hero__subtitle">《偏向你的伞》</p>

        <div class="title-hero__premise">
          <p class="title-hero__premise-lead">
            有些话，人说了一半。<br />
            剩下的，旧物替他们记得。
          </p>
          <p class="title-hero__premise-copy">
            你是这间店的主理人，鲸鲸是你的小助手。入夜，你们一起听旧物说起那些没说出口的「我爱你」。打烊后，鲸鲸回到你的电脑桌面，陪你过自己的日子。
          </p>
        </div>

        <div class="world-steps" aria-label="事务所的三个秘密">
          <span><b>01</b> 旧物会开口</span>
          <span><b>02</b> 记忆会偏听</span>
          <span><b>03</b> 爱要重新听见</span>
        </div>
      </div>

      <aside class="title-menu">
        <div class="title-menu__status">
          <span class="title-menu__lamp" aria-hidden="true"></span>
          <div>
            <p>雨夜 · 事务所尚有一盏灯</p>
            <span>当前收录第一案《偏向你的伞》</span>
          </div>
        </div>

        <nav class="title-menu__nav" aria-label="主菜单">
          <button
            class="menu-button menu-button--primary"
            type="button"
            :disabled="busy"
            @click="handleStart"
          >
            <span>
              <b>开始游戏</b>
              <small>推门进店 · 从雨夜序章开始</small>
            </span>
            <i aria-hidden="true">→</i>
          </button>
          <button
            class="menu-button"
            type="button"
            :disabled="busy || !game.hasSave"
            @click="handleContinue"
          >
            <span>
              <b>
                {{
                  game.hasSave && game.savedAt
                    ? `继续游戏 · ${formatSavedAt(game.savedAt)}`
                    : '继续游戏 · 暂无存档'
                }}
              </b>
              <small>{{ game.hasSave ? '回到上次熄灯前的进度' : '先完成一次委托，让灯为你留着' }}</small>
            </span>
            <i aria-hidden="true">→</i>
          </button>
          <RouterLink class="menu-button" to="/archive">
            <span>
              <b>结局图鉴</b>
              <small>旧物志 · 已走过的伞下结局</small>
            </span>
            <i aria-hidden="true">→</i>
          </RouterLink>
          <button class="menu-button" type="button" @click="showSettings = true">
            <span>
              <b>设置</b>
              <small>音乐 · 配音 · 音效</small>
            </span>
            <i aria-hidden="true">→</i>
          </button>
        </nav>

        <p class="title-menu__note">
          交互式序章 + 六场完整剧情 + 四结局<br />
          角色语音与章节 BGM 为可替换试玩版
        </p>
      </aside>
    </section>

    <SettingsModal :open="showSettings" @close="showSettings = false" />
  </main>
</template>

<style scoped>
.title-page {
  position: relative;
  min-height: 100vh;
  display: grid;
  align-items: center;
  overflow: hidden;
  padding: clamp(20px, 4vw, 56px);
  background: #10151c;
  color: #f3eee4;
  isolation: isolate;
}

.title-page__backdrop {
  position: absolute;
  inset: 0;
  z-index: -4;
  width: 100%;
  height: 100%;
  object-fit: cover;
  object-position: 56% center;
  filter: saturate(0.86) contrast(1.03);
  transform: scale(1.025);
}

.title-page__veil {
  position: absolute;
  inset: 0;
  z-index: -3;
  background:
    linear-gradient(90deg, rgb(6 10 16 / 88%) 0%, rgb(8 13 20 / 66%) 42%, rgb(5 9 15 / 40%) 72%, rgb(4 8 14 / 62%) 100%),
    linear-gradient(180deg, rgb(4 7 12 / 44%) 0%, transparent 32%, rgb(4 7 12 / 54%) 100%);
}

.title-page__rain {
  position: absolute;
  inset: -20%;
  z-index: -2;
  pointer-events: none;
  background-image: repeating-linear-gradient(
    104deg,
    transparent 0,
    transparent 46px,
    rgb(205 224 242 / 12%) 47px,
    transparent 48px,
    transparent 91px
  );
  background-size: 180px 180px;
  transform: rotate(-2deg);
  animation: title-rain 1.8s linear infinite;
  opacity: 0.45;
}

.title-page__rain--far {
  background-size: 110px 110px;
  opacity: 0.24;
  animation-duration: 2.6s;
}

.title-page__rain--near {
  filter: blur(0.4px);
  mask-image: linear-gradient(to bottom, rgb(0 0 0 / 22%), #000 72%);
}

.title-shell {
  width: min(1180px, 100%);
  margin: 0 auto;
  display: grid;
  grid-template-columns: minmax(0, 1.25fr) minmax(330px, 0.75fr);
  gap: clamp(36px, 7vw, 96px);
  align-items: center;
}

.title-hero {
  max-width: 670px;
  text-shadow: 0 3px 24px rgb(0 0 0 / 58%);
}

.title-hero__case {
  margin: 0 0 18px;
  color: #d8bd8e;
  font-family: var(--font-sans);
  font-size: 13px;
  letter-spacing: 0.32em;
}

.title-hero__name {
  display: grid;
  width: max-content;
  max-width: 100%;
  margin: 0;
  color: #f6f0e5;
  font-family: var(--font-serif);
  font-size: clamp(48px, 7.2vw, 92px);
  font-weight: 600;
  line-height: 1.05;
  letter-spacing: 0.1em;
}

.title-hero__name span:last-child {
  margin-left: 0.72em;
  color: #d9c19b;
}

.title-hero__subtitle {
  margin: 18px 0 0;
  color: #d8d2c7;
  font-family: var(--font-serif);
  font-size: clamp(20px, 2vw, 27px);
  letter-spacing: 0.16em;
}

.title-hero__premise {
  max-width: 590px;
  margin-top: clamp(30px, 5vh, 52px);
  padding-left: 20px;
  border-left: 2px solid #c7a56f;
}

.title-hero__premise-lead {
  margin: 0;
  color: #f2dfbd;
  font-family: var(--font-serif);
  font-size: clamp(21px, 2.2vw, 29px);
  line-height: 1.65;
  letter-spacing: 0.05em;
}

.title-hero__premise-copy {
  max-width: 34em;
  margin: 14px 0 0;
  color: rgb(235 231 221 / 72%);
  font-family: var(--font-serif);
  font-size: 15px;
  line-height: 1.9;
}

.world-steps {
  display: flex;
  flex-wrap: wrap;
  gap: 10px 22px;
  margin-top: 24px;
  color: rgb(240 233 220 / 72%);
  font-family: var(--font-sans);
  font-size: 13px;
  letter-spacing: 0.06em;
}

.world-steps span {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}

.world-steps b {
  color: #d2ad72;
  font-family: var(--font-mono);
  font-size: 11px;
  font-weight: 500;
}

.title-menu {
  padding: clamp(22px, 3vw, 34px);
  border: 1px solid rgb(238 220 188 / 20%);
  border-radius: 18px;
  background: rgb(10 15 23 / 68%);
  box-shadow: 0 28px 70px rgb(0 0 0 / 42%);
  backdrop-filter: blur(16px) saturate(1.08);
}

.title-menu__status {
  display: flex;
  align-items: center;
  gap: 12px;
  padding-bottom: 18px;
  border-bottom: 1px solid rgb(238 220 188 / 16%);
}

.title-menu__lamp {
  width: 9px;
  height: 9px;
  flex: none;
  border-radius: 50%;
  background: #efc47f;
  box-shadow: 0 0 0 5px rgb(239 196 127 / 12%), 0 0 18px rgb(239 196 127 / 75%);
}

.title-menu__status p,
.title-menu__status span {
  margin: 0;
}

.title-menu__status p {
  color: #f0e8d8;
  font-family: var(--font-serif);
  font-size: 14px;
}

.title-menu__status span {
  display: block;
  margin-top: 4px;
  color: rgb(232 227 216 / 54%);
  font-family: var(--font-sans);
  font-size: 12px;
}

.title-menu__nav {
  display: grid;
  gap: 10px;
  margin-top: 18px;
}

.menu-button {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 14px;
  width: 100%;
  min-height: 64px;
  padding: 11px 15px;
  border: 1px solid rgb(238 220 188 / 15%);
  border-radius: 10px;
  background: rgb(255 255 255 / 4%);
  color: #eee8dd;
  font-family: var(--font-sans);
  text-align: left;
  text-decoration: none;
  cursor: pointer;
  transition: border-color 0.2s ease, background 0.2s ease, transform 0.2s ease;
}

.menu-button span {
  display: grid;
  gap: 3px;
}

.menu-button b {
  font-size: 15px;
  font-weight: 500;
  letter-spacing: 0.03em;
}

.menu-button small {
  color: rgb(234 228 216 / 50%);
  font-size: 11px;
  font-weight: 400;
}

.menu-button i {
  color: rgb(238 216 180 / 54%);
  font-family: var(--font-mono);
  font-size: 18px;
  font-style: normal;
  transition: transform 0.2s ease;
}

.menu-button:hover:not(:disabled) {
  border-color: rgb(235 201 144 / 58%);
  background: rgb(255 245 225 / 8%);
  transform: translateX(2px);
}

.menu-button:hover:not(:disabled) i {
  transform: translateX(3px);
}

.menu-button:focus-visible {
  outline: 2px solid #e2bd80;
  outline-offset: 3px;
}

.menu-button--primary {
  border-color: rgb(229 188 125 / 66%);
  background: linear-gradient(135deg, #b78545, #8a612f);
  color: #fff8e9;
  box-shadow: 0 12px 32px rgb(113 70 23 / 32%);
}

.menu-button--primary small {
  color: rgb(255 248 233 / 72%);
}

.menu-button--primary i {
  color: #fff4dd;
}

.menu-button--primary:hover:not(:disabled) {
  border-color: #f1cf98;
  background: linear-gradient(135deg, #c69450, #9b713b);
}

.menu-button:disabled {
  cursor: not-allowed;
  opacity: 0.45;
}

.title-menu__note {
  margin: 18px 0 0;
  color: rgb(230 225 214 / 42%);
  font-family: var(--font-sans);
  font-size: 11px;
  line-height: 1.8;
  text-align: center;
}

@keyframes title-rain {
  from {
    translate: 0 -90px;
  }

  to {
    translate: 18px 90px;
  }
}

@media (max-width: 860px) {
  .title-page {
    align-items: start;
    padding: 18px 14px 32px;
  }

  .title-page__backdrop {
    object-position: 57% center;
  }

  .title-shell {
    grid-template-columns: 1fr;
    gap: 26px;
    padding-top: 14px;
  }

  .title-hero {
    max-width: 560px;
    padding: 14px 8px 0;
  }

  .title-hero__name {
    font-size: clamp(46px, 13vw, 72px);
  }

  .title-hero__premise {
    margin-top: 28px;
  }

  .title-menu {
    background: rgb(8 13 21 / 78%);
  }
}

@media (prefers-reduced-motion: reduce) {
  .title-page__rain {
    animation: none;
  }
}
</style>
