<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import ClueBook from '@/components/clue-book/ClueBook.vue'
import ClueCard from '@/components/clue-book/ClueCard.vue'
import ChoiceList from '@/components/dialogue/ChoiceList.vue'
import DialogueBox from '@/components/dialogue/DialogueBox.vue'
import DialogueHistory from '@/components/dialogue/DialogueHistory.vue'
import MessageComposer from '@/components/dialogue/MessageComposer.vue'
import RestoreBoard from '@/components/restore-board/RestoreBoard.vue'
import TruthRehear from '@/components/scene/TruthRehear.vue'
import CharacterSprite from '@/components/scene/CharacterSprite.vue'
import GuestSprite from '@/components/scene/GuestSprite.vue'
import SceneBackdrop from '@/components/scene/SceneBackdrop.vue'
import UmbrellaEvidence from '@/components/scene/UmbrellaEvidence.vue'
import SceneIntro from '@/components/scene/SceneIntro.vue'
import FirstCaseArt from '@/components/scene/FirstCaseArt.vue'
import StageNarration from '@/components/scene/StageNarration.vue'
import BackButton from '@/components/ui/BackButton.vue'
import { getCluesByScene } from '@/systems/content/clueCatalog'
import type {
  ActionNode,
  CheckpointNode,
  ChoiceNode,
  ClueNode,
  ComposerNode,
  DialogueNode,
  EndingNode,
  MemoryNode,
  NarrationNode,
  RestoreNode,
  RehearingNode,
} from '@/systems/narrative/sceneLoader'
import { getScene } from '@/systems/narrative/sceneLoader'
import { bgmTrackForScene } from '@/systems/audio/bgmSynth'
import { useGameStore } from '@/stores/game'
import { useDialogueHistoryStore } from '@/stores/dialogueHistory'
import { useAudioStore } from '@/stores/audio'
import { useSettingsStore } from '@/stores/settings'

const props = defineProps<{
  context:
    | 'office'
    | 'workbench'
    | 'investigation'
    | 'memory'
    | 'restore'
    | 'recommit'
    | 'message'
}>()

const game = useGameStore()
const dialogueHistory = useDialogueHistoryStore()
const audio = useAudioStore()
const settings = useSettingsStore()
const route = useRoute()
const router = useRouter()

const LAYER_LABELS: Record<string, string> = {
  reality: '现实层',
  mind: '心意层',
  memory: '记忆层',
  restore: '还原层',
}

const layerLabel = computed(() => LAYER_LABELS[game.currentLayer] ?? '现实层')
const meta = computed(() => game.scene?.meta ?? null)

// 舞台指示（narration stage）独立居中呈现，不进入底部对话框
const stageNarrationNode = computed<NarrationNode | null>(() => {
  const node = game.node
  return node && node.type === 'narration' && node.variant === 'stage' ? node : null
})

// 全屏舞台旁白（黑场字幕式演出）时进入沉浸模式：临时收起线索册，让背景与文字居中
const vignette = computed(() => game.node?.vignette)
const fullFrame = computed(() => ['dark', 'cup', 'watch', 'rain', 'case'].includes(vignette.value ?? ''))
const cinematic = computed(() => Boolean(stageNarrationNode.value || vignette.value))

const dialogueNode = computed<DialogueNode | NarrationNode | MemoryNode | null>(() => {
  const node = game.node
  if (!node) {
    return null
  }
  if (node.type === 'dialogue' || node.type === 'memory') {
    return node
  }
  return node.type === 'narration' && node.variant !== 'stage' ? node : null
})

const clueNode = computed<ClueNode | null>(() =>
  game.node?.type === 'clue' ? game.node : null,
)

const choiceNode = computed<ChoiceNode | ActionNode | null>(() => {
  const node = game.node
  return node && (node.type === 'choice' || node.type === 'action') ? node : null
})

const checkpointNode = computed<CheckpointNode | null>(() =>
  game.node?.type === 'checkpoint' ? game.node : null,
)

const restoreNode = computed<RestoreNode | null>(() =>
  game.node?.type === 'restore' ? game.node : null,
)

const composerNode = computed<ComposerNode | null>(() =>
  game.node?.type === 'composer' ? game.node : null,
)

const rehearingNode = computed<RehearingNode | null>(() =>
  game.node?.type === 'rehearing' ? game.node : null,
)

const endingNode = computed<EndingNode | null>(() =>
  game.node?.type === 'ending' ? game.node : null,
)

const clueHighlight = computed(() => clueNode.value?.clue_id ?? null)

// 阿倾以拟人形象贯穿全案：剧本设定"只有主理人看得见它"，玩家视角即主理人视角，
// 因此事务所、心意层、林家、电话、南站还原与第六场均应显示拟人立绘（现实层中他人看不见）。
const showSprite = computed(
  () => !game.finished && Boolean(game.sceneId) && game.sceneId !== 'scene_00_prologue'
    && !vignette.value && game.nodeId !== 'scene_01_arrival.sfx_door',
)

// 说话人联动：阿倾说话时立绘提亮聚焦
const aqingSpeaking = computed(() => {
  const node = game.node
  return node?.type === 'dialogue' && node.speaker === '阿倾'
})

// 配角立绘：dialogue 节点的说话人为配角时在舞台左侧显示（小满按场景分童年/成年）
const guestSpeaker = computed(() => {
  const node = game.node
  if (node?.type !== 'dialogue' || node.direction?.includes('声音碎片')) {
    return null
  }
  return node.speaker
})

// 断伞证物：工作台检查解锁「新断骨与灰色颗粒」（clue_04）后展示
const showUmbrellaEvidence = computed(
  () => props.context === 'workbench' && game.clueIds.includes('clue_04'),
)

// 阿倾情绪差分：跟随其 dialogue 节点的 emotion 字段；非阿倾节点保持上一状态
const aqingEmotion = ref('笃定')

watch(
  () => game.node,
  (node) => {
    if (node?.type === 'dialogue' && node.speaker === '阿倾' && node.emotion) {
      aqingEmotion.value = node.emotion
    }
  },
)

// 节点级背景覆盖：节点显式给 background 时换景；空串清除覆盖；未声明则保持（粘性换场）。
// 同时监听 sceneId：切场景（含调查枢纽与各子线互跳）时丢弃上一场的粘性覆盖，
// 并按新场景当前节点的 background 初始化，避免首节点背景被随后的清空逻辑抹掉。
const bgOverride = ref('')

watch(
  () => [game.sceneId, game.node] as const,
  ([sceneId, node], oldValue) => {
    const sceneChanged = !oldValue || oldValue[0] !== sceneId
    if (sceneChanged) {
      bgOverride.value = node?.background !== undefined ? node.background : ''
      return
    }
    if (node?.background !== undefined) {
      bgOverride.value = node.background
    }
  },
  { immediate: true },
)

// ---- 线索册：桌面为侧栏折叠；窄屏为覆盖式抽屉，使用独立开关 ----
const clueBookCollapsed = computed(() => settings.clueBookCollapsed)

const mobileBookOpen = ref(false)
const isMobileLayout = ref(
  typeof window !== 'undefined' && window.matchMedia('(max-width: 960px)').matches,
)

if (typeof window !== 'undefined') {
  const mobileQuery = window.matchMedia('(max-width: 960px)')
  mobileQuery.addEventListener('change', (event) => {
    isMobileLayout.value = event.matches
    if (!event.matches) {
      mobileBookOpen.value = false
    }
  })
}

/** 折叠/抽屉关闭期间解锁的新线索数：按钮上显示未读徽标 */
const unreadClueCount = ref(0)

const showUnreadBadge = computed(
  () =>
    unreadClueCount.value > 0 &&
    (isMobileLayout.value ? !mobileBookOpen.value : clueBookCollapsed.value),
)

watch(
  () => game.clueIds.length,
  (count, previous) => {
    if (previous === undefined || count <= previous) {
      return
    }
    const hidden = isMobileLayout.value ? !mobileBookOpen.value : clueBookCollapsed.value
    if (hidden) {
      unreadClueCount.value += count - previous
    }
  },
)

function toggleClueBook() {
  if (isMobileLayout.value) {
    mobileBookOpen.value = !mobileBookOpen.value
    if (mobileBookOpen.value) {
      unreadClueCount.value = 0
    }
    return
  }
  settings.toggleClueBook()
  if (!clueBookCollapsed.value) {
    unreadClueCount.value = 0
  }
}

/** 窄屏舞台自身是滚动容器，切场景时回到顶部 */
const stageRef = ref<HTMLElement | null>(null)

function resetStageScroll() {
  if (stageRef.value) {
    stageRef.value.scrollTop = 0
  }
}

const workbenchClues = computed(() =>
  props.context === 'workbench' ? getCluesByScene('scene_02_inspection') : [],
)

const INTERACTIVE_NODE_TYPES: ReadonlySet<string> = new Set([
  'choice',
  'action',
  'composer',
  'restore',
  'rehearing',
])

const cueLabel = computed(() => {
  // 选择/行动/拼句/还原等交互节点需要玩家专注操作，隐藏瞬时提示避免遮挡标题
  const node = game.node
  if (node && INTERACTIVE_NODE_TYPES.has(node.type)) {
    return null
  }
  const cue = game.lastCue
  if (!cue || !cueVisible.value) {
    return null
  }
  if (cue.kind === 'audio') {
    return { tag: '音效', text: cue.text ?? cue.cue }
  }
  return { tag: '灯光', text: cue.text ?? cue.layer }
})

// 音效/灯光提示为瞬时反馈，出现数秒后自动淡出，避免常驻遮挡界面
const cueVisible = ref(false)
let cueTimer: ReturnType<typeof setTimeout> | null = null

watch(
  () => game.lastCue,
  (cue) => {
    if (!cue) {
      return
    }
    cueVisible.value = true
    if (cueTimer) {
      clearTimeout(cueTimer)
    }
    cueTimer = setTimeout(() => {
      cueVisible.value = false
    }, 4500)
  },
  { flush: 'sync' },
)

const checkpointNextTitle = computed(() => {
  const node = checkpointNode.value
  if (!node) {
    return null
  }
  const nextSceneId = node.next_scene ?? game.scene?.next_scene
  if (!nextSceneId) {
    return null
  }
  return getScene(nextSceneId)?.title ?? nextSceneId
})

const checkpointActionLabel = computed(() =>
  checkpointNextTitle.value ? `进入${checkpointNextTitle.value}` : '完成本场检查',
)

let busy = false

const dialogueBoxRef = ref<InstanceType<typeof DialogueBox> | null>(null)

// ---- 对话历史（本场回看）：覆盖式面板，打开时阻断推进 ----
const historyOpen = ref(false)

function toggleHistory() {
  historyOpen.value = !historyOpen.value
}

function closeTransientPanels() {
  historyOpen.value = false
}

/** 两段式推进：打字未完先跳过打字，再真正推进 */
function tryAdvance() {
  if (
    historyOpen.value ||
    mobileBookOpen.value ||
    rehearingNode.value ||
    dialogueBoxRef.value?.skipTyping()
  ) {
    return
  }
  void handleAdvance()
}

async function handleAdvance() {
  if (busy || game.finished || !game.isAdvanceable) {
    return
  }
  busy = true
  try {
    await game.advance()
  } finally {
    busy = false
  }
}

async function handleSelect(optionId: string) {
  if (busy) {
    return
  }
  busy = true
  try {
    await game.choose(optionId)
  } finally {
    busy = false
  }
}

function toggleMuted() {
  const next = !settings.muted
  settings.setMuted(next)
  audio.setMuted(next)
}

function handleKeydown(event: KeyboardEvent) {
  if (
    event.defaultPrevented ||
    event.repeat ||
    event.altKey ||
    event.ctrlKey ||
    event.metaKey
  ) {
    return
  }
  if (historyOpen.value) {
    if (event.key === 'Escape' || event.key.toLowerCase() === 'h') {
      event.preventDefault()
      closeTransientPanels()
      return
    }
  }
  if (event.key === 'Escape' && mobileBookOpen.value) {
    mobileBookOpen.value = false
    return
  }
  const target = event.target as HTMLElement | null
  const tag = target?.tagName
  if (
    tag === 'INPUT' ||
    tag === 'TEXTAREA' ||
    tag === 'SELECT' ||
    tag === 'BUTTON' ||
    tag === 'A'
  ) {
    return
  }
  // 对话历史打开期间，除面板自身按钮外不响应推进键
  if (historyOpen.value) {
    return
  }
  if (event.key === 'Enter' || event.key === ' ') {
    if (game.finished || !game.isAdvanceable) {
      return
    }
    event.preventDefault()
    tryAdvance()
  }
  if (event.key.toLowerCase() === 'h' && !fullFrame.value) {
    event.preventDefault()
    toggleHistory()
  }
  if (event.key.toLowerCase() === 'c' && !vignette.value) {
    event.preventDefault()
    toggleClueBook()
  }
}

function formatTime(iso: string) {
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
    second: '2-digit',
  })
}

// ---- 演出状态机：黑场过渡、幕间字幕、骤停闪、音频联动 ----
const blackout = ref(false)
const introVisible = ref(false)
const cutoffFlash = ref(false)

let introTimer: ReturnType<typeof setTimeout> | null = null
let blackoutTimer: ReturnType<typeof setTimeout> | null = null
let cutoffTimer: ReturnType<typeof setTimeout> | null = null

// ---- 存档 toast：UI 层自行控制显示时长，不依赖 store 内部定时器 ----
const toastVisible = ref(false)
let toastTimer: ReturnType<typeof setTimeout> | null = null

watch(
  () => game.notice,
  (value) => {
    if (!value) {
      toastVisible.value = false
      return
    }
    toastVisible.value = true
    if (toastTimer) {
      clearTimeout(toastTimer)
    }
    toastTimer = setTimeout(() => {
      toastVisible.value = false
    }, 3200)
  },
)

watch(
  () => game.sceneId,
  (sceneId, oldSceneId) => {
    if (!sceneId) {
      return
    }
    // 背景覆盖由 sceneId/node 联合 watcher 按新场景首节点统一处理。
    // 窄屏切换场景后收起线索抽屉，并复位舞台内部滚动与页面滚动。
    mobileBookOpen.value = false
    historyOpen.value = false
    resetStageScroll()
    window.scrollTo(0, 0)

    // 场景切换：先亮出幕间字幕，再释放灯光渐暗的黑场
    introVisible.value = !vignette.value
    if (introTimer) {
      clearTimeout(introTimer)
    }
    introTimer = setTimeout(() => {
      introVisible.value = false
    }, 2600)
    if (oldSceneId) {
      if (blackoutTimer) {
        clearTimeout(blackoutTimer)
      }
      blackoutTimer = setTimeout(() => {
        blackout.value = false
      }, 600)
    }
  },
)

watch(
  () => [game.sceneId, game.currentLayer] as const,
  ([sceneId, layer]) => {
    if (!sceneId) return
    audio.startRain()
    audio.setRainDistant(layer !== 'reality')
  },
  { immediate: true },
)

watch(
  () => [game.sceneId, game.currentLayer, game.nodeId] as const,
  ([sceneId, layer, nodeId]) => {
    if (sceneId) {
      audio.setBgm(vignette.value === 'dark' ? null : bgmTrackForScene(sceneId, layer, nodeId))
      if (nodeId === 'scene_00_prologue.door_shadow') audio.playSfx('door_knock')
      if (vignette.value === 'watch' || nodeId === 'scene_05_recommit.pause') audio.playSfx('clock_tick')
      if (vignette.value === 'shadow') audio.playSfx('motion_light')
      if (vignette.value === 'shape') audio.playSfx('memory_shimmer')
    }
  },
  { immediate: true },
)

watch(
  () => game.lastCue,
  (cue) => {
    if (!cue) {
      return
    }
    if (cue.kind === 'visual' && cue.effect === 'light_fade_out') {
      blackout.value = true
    }
    if (cue.kind === 'visual' && cue.effect === 'return_to_studio') {
      bgOverride.value = 'workbench'
    }
    if (cue.kind === 'audio') {
      // 声音是证据的一部分：audio 节点统一走合成音效映射（含环境抽空特判）
      audio.triggerAudioCue(cue.cue)
    }
  },
  { flush: 'sync' },
)

watch(
  () => game.node,
  (node) => {
    if (node?.type === 'narration' && node.effect === 'sound_cutoff') {
      cutoffFlash.value = true
      if (cutoffTimer) {
        clearTimeout(cutoffTimer)
      }
      cutoffTimer = setTimeout(() => {
        cutoffFlash.value = false
      }, 420)
    }
  },
)

onBeforeUnmount(() => {
  window.removeEventListener('keydown', handleKeydown)
  if (introTimer) clearTimeout(introTimer)
  if (blackoutTimer) clearTimeout(blackoutTimer)
  if (cutoffTimer) clearTimeout(cutoffTimer)
  if (toastTimer) clearTimeout(toastTimer)
  if (cueTimer) clearTimeout(cueTimer)
  audio.stopAll()
})

watch(
  () => game.screenRoute,
  async (target) => {
    if (!game.sceneId) {
      return
    }
    if (target !== route.path) {
      await router.replace(target)
    }
  },
)

onMounted(async () => {
  window.addEventListener('keydown', handleKeydown)
  if (!game.sceneId) {
    const restored = await game.continueGame()
    if (!restored) {
      await router.replace('/')
      return
    }
  }
  if (game.screenRoute !== route.path) {
    await router.replace(game.screenRoute)
  }
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', handleKeydown)
})
</script>

<template>
  <div
    class="scene-player"

    :data-reading-paused="historyOpen || mobileBookOpen || !!rehearingNode || blackout || (introVisible && !vignette)"
    :data-scene="game.sceneId"
    :data-layer="game.currentLayer"
    :data-vignette="vignette"
    :class="[`scene-player--${context}`, { 'scene-player--full': fullFrame }]"
  >
    <SceneBackdrop
      :layer="game.currentLayer"
      :scene-id="game.sceneId"
      :override-key="bgOverride || undefined"
    />
    <SceneIntro
      :show="introVisible && !vignette"
      :time="game.scene?.meta.time"
      :location="game.scene?.meta.location"
    />
    <div class="scene-blackout" :class="{ 'scene-blackout--active': blackout }" aria-hidden="true"></div>
    <div
      class="scene-blackout scene-blackout--flash"
      :class="{ 'scene-blackout--active': cutoffFlash }"
      aria-hidden="true"
    ></div>

    <header class="scene-player__header">
      <div class="scene-player__heading">
        <p class="scene-player__eyebrow">
          <template v-if="meta">{{ meta.time }} · {{ meta.location }}</template>
          <template v-else>万物告白事务所</template>
        </p>
        <h1 class="scene-player__title">{{ game.scene?.title ?? '加载中…' }}</h1>
      </div>
      <div class="scene-player__controls">
        <button
          type="button"
          class="mute-button book-toggle history-toggle"
          :aria-expanded="historyOpen"
          title="对话历史（H）"
          @click="toggleHistory"
        >
          <svg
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
            <path d="M8 6h12M8 12h12M8 18h8" />
            <circle cx="4" cy="6" r="0.9" fill="currentColor" stroke="none" />
            <circle cx="4" cy="12" r="0.9" fill="currentColor" stroke="none" />
            <circle cx="4" cy="18" r="0.9" fill="currentColor" stroke="none" />
          </svg>
          <span>对话历史</span>
        </button>
        <button
          type="button"
          class="mute-button book-toggle"
          :disabled="Boolean(vignette)"
          :aria-expanded="isMobileLayout ? mobileBookOpen : !clueBookCollapsed"
          title="线索册（C）"
          @click="toggleClueBook"
        >
          <svg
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
            <path d="M4 19.5A2.5 2.5 0 0 1 6.5 17H20" />
            <path d="M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2z" />
          </svg>
          <span>线索册</span>
          <span v-if="showUnreadBadge" class="book-toggle__badge">
            {{ unreadClueCount }}
          </span>
        </button>
        <button
          type="button"
          class="mute-button"
          :class="{ 'mute-button--muted': settings.muted }"
          :aria-label="settings.muted ? '取消静音' : '一键静音'"
          @click="toggleMuted"
        >
          <svg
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
            <path d="M11 5L6 9H2v6h4l5 4z" />
            <template v-if="!settings.muted">
              <path d="M15.54 8.46a5 5 0 0 1 0 7.07" />
              <path d="M19.07 4.93a10 10 0 0 1 0 14.14" />
            </template>
            <template v-else>
              <line x1="23" y1="9" x2="17" y2="15" />
              <line x1="17" y1="9" x2="23" y2="15" />
            </template>
          </svg>
        </button>
        <BackButton />
        <span class="layer-badge">{{ layerLabel }}</span>
      </div>
    </header>

    <div
      v-if="context === 'workbench' && game.scene"
      class="workbench-progress"
      aria-label="检查进度"
    >
      <span class="workbench-progress__label">检查进度</span>
      <ul class="workbench-progress__list">
        <li
          v-for="clue in workbenchClues"
          :key="clue.id"
          class="progress-pip"
          :class="{ 'progress-pip--done': game.clueIds.includes(clue.id) }"
        >
          <span class="progress-pip__dot" aria-hidden="true"></span>
          <span>{{ clue.name }}</span>
        </li>
      </ul>
    </div>

    <p v-if="!game.scene" class="scene-player__loading">正在读取存档……</p>

    <div
      v-else
      class="scene-player__layout"
      :class="{ 'scene-player__layout--cinematic': cinematic }"
    >
      <section :inert="mobileBookOpen" ref="stageRef" class="stage" @click.self="tryAdvance">
        <div class="stage__art">
          <FirstCaseArt v-if="vignette" :phase="vignette" />
          <UmbrellaEvidence :visible="showUmbrellaEvidence" />
          <GuestSprite :scene-id="game.sceneId" :speaker="guestSpeaker" />
          <CharacterSprite
            :visible="showSprite"
            :speaking="aqingSpeaking"
            :emotion="aqingEmotion"
          />
        </div>

        <div v-if="cueLabel && !vignette" class="stage__cue">
          <span class="stage__cue-tag">{{ cueLabel.tag }}</span>
          <span class="stage__cue-text">{{ cueLabel.text }}</span>
        </div>

        <section v-if="game.finished" class="finish-card">
          <p class="finish-card__eyebrow">P0 垂直切片</p>
          <h2 class="finish-card__title">第二场 初次检查 · 结束</h2>
          <p class="finish-card__text">
            第一、二场已跑通：加载场景 → 推进节点 → 选择分支 → 写入状态 → checkpoint 自动存档 → 恢复。
          </p>
          <p class="finish-card__text">
            本次共收录 {{ game.clueDefinitions.length }} 条线索<template
              v-if="game.variables.attitude"
            >，主理人态度记录为“{{ game.variables.attitude }}”</template>。
          </p>
          <div class="finish-card__actions">
            <RouterLink class="primary-button" to="/">回到标题页</RouterLink>
          </div>
        </section>

        <template v-else>
          <StageNarration
            v-if="stageNarrationNode"
            :key="stageNarrationNode.id"
            :node="stageNarrationNode"
            @advance="tryAdvance"
          />

          <DialogueBox
            v-else-if="dialogueNode"
            ref="dialogueBoxRef"
            :node="dialogueNode"
            :layer="game.currentLayer"
            @advance="tryAdvance"
          />

          <ClueCard
            v-else-if="clueNode"
            :clue-id="clueNode.clue_id"
            :title="clueNode.title"
            :description="clueNode.description"
            @advance="handleAdvance"
          />

          <ChoiceList
            v-else-if="choiceNode"
            :prompt="choiceNode.prompt"
            :hint="choiceNode.hint"
            :options="game.availableOptions"
            :statuses="game.optionStatuses"
            :layout="choiceNode.type === 'choice' ? choiceNode.layout : 'list'"
            @select="handleSelect"
          />

          <RestoreBoard
            v-else-if="restoreNode"
            :key="restoreNode.id"
            :node="restoreNode"
          />

          <MessageComposer
            v-else-if="composerNode"
            :key="composerNode.id"
            :prompt="composerNode.prompt"
            :hint="composerNode.hint"
          />

          <TruthRehear
            v-else-if="rehearingNode"
            :key="rehearingNode.id"
            :node="rehearingNode"
            @advance="handleAdvance"
          />

          <section v-else-if="endingNode" class="checkpoint-card">
            <p class="checkpoint-card__eyebrow">结局已判定</p>
            <h2 class="checkpoint-card__title">结局卡已生成</h2>
            <p class="checkpoint-card__text">
              主理人的最终行动已经写入，结局判定完成。
            </p>
            <RouterLink class="primary-button" to="/ending">查看结局</RouterLink>
          </section>

          <section v-else-if="checkpointNode" class="checkpoint-card">
            <p class="checkpoint-card__eyebrow">自动存档</p>
            <h2 class="checkpoint-card__title">{{ checkpointNode.label }}</h2>
            <p class="checkpoint-card__text">
              进度已写入本地存档，可在标题页选择“继续游戏”恢复。
            </p>
            <p v-if="game.lastSavedAt" class="checkpoint-card__time">
              保存时间：{{ formatTime(game.lastSavedAt) }}
            </p>
            <button type="button" class="primary-button" @click="handleAdvance">
              {{ checkpointActionLabel }}
            </button>
          </section>

          <section v-else class="checkpoint-card">
            <p class="checkpoint-card__eyebrow">节点</p>
            <h2 class="checkpoint-card__title">{{ game.node?.type }}</h2>
            <p class="checkpoint-card__text">此节点类型的界面待后续场景接入。</p>
            <button type="button" class="primary-button" @click="handleAdvance">
              继续
            </button>
          </section>
        </template>
      </section>

      <div
        class="scene-player__book"
        :inert="isMobileLayout ? !mobileBookOpen : clueBookCollapsed || cinematic"
        :class="{
          'scene-player__book--collapsed': clueBookCollapsed,
          'scene-player__book--mobile-open': mobileBookOpen,
        }"
      >
        <aside class="scene-player__aside">
          <ClueBook :unlocked-ids="game.clueIds" :highlight-id="clueHighlight" />
        </aside>
      </div>
      <div
        class="scene-player__book-scrim"
        :class="{ 'scene-player__book-scrim--show': mobileBookOpen }"
        aria-hidden="true"
        @click="mobileBookOpen = false"
      ></div>
    </div>

    <DialogueHistory
      :open="historyOpen"
      :scene-title="game.scene?.title"
      :entries="dialogueHistory.entries"
      @close="closeTransientPanels"
    />

    <Transition name="toast">
      <button
        v-if="game.notice && toastVisible && !vignette"
        type="button"
        class="scene-toast"
        @click="game.dismissNotice()"
      >
        {{ game.notice }}
      </button>
    </Transition>
  </div>
</template>

<style scoped>
.scene-player {
  /* 夜间玻璃剧场：与吸顶栏、线索册统一为深色半透明面板，
     让全屏背景与立绘成为主视觉，避免暖白卡片与黑玻璃硬拼。 */
  --scene-bg: #0a0e17;
  --scene-text: #f2ede2;
  --scene-muted: rgb(236 231 220 / 66%);
  --scene-border: rgb(255 255 255 / 15%);
  --scene-surface: rgb(17 22 33 / 76%);
  --scene-accent: #a9c6ef;
  --scene-guest: #63d3c3;
  --scene-button-text: #0d1422;
  --scene-card-shadow: 0 20px 48px rgb(0 0 0 / 46%);

  height: 100vh;
  height: 100dvh;
  display: flex;
  flex-direction: column;
  padding: var(--space-5) clamp(var(--space-4), 4vw, var(--space-7)) var(--space-5);
  background:
    radial-gradient(
      circle at 12% 0%,
      color-mix(in srgb, var(--scene-accent) 10%, transparent) 0%,
      transparent 42%
    ),
    var(--scene-bg);
  color: var(--scene-text);
  transition:
    background-color 0.5s ease,
    color 0.5s ease;
}

.scene-player[data-layer='mind'],
.scene-player[data-layer='memory'],
.scene-player[data-layer='restore'] {
  --scene-bg: var(--color-mind-bg);
  --scene-text: var(--color-mind-text);
  --scene-muted: color-mix(in srgb, var(--color-mind-text) 68%, transparent);
  --scene-border: color-mix(in srgb, var(--color-mind-text) 26%, transparent);
  --scene-surface: rgb(15 23 40 / 72%);
  --scene-accent: #b9d2ff;
  --scene-guest: #7fe0d2;
  --scene-button-text: #0d1422;
  --scene-card-shadow: 0 22px 52px rgb(0 0 0 / 52%);
}

.scene-player__header {
  position: sticky;
  top: 0;
  z-index: 10;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-4);
  max-width: var(--page-max-width);
  margin: 0 auto;
  padding: var(--space-2) var(--space-4);
  border: 1px solid rgb(255 255 255 / 12%);
  border-radius: var(--radius-lg);
  background: rgb(10 13 20 / 55%);
  backdrop-filter: blur(8px);
  /* 玻璃吸顶栏固定浅色文字环境，不随世界层变量变化 */
  --scene-text: #e8e6de;
  --scene-muted: rgb(232 230 222 / 62%);
  --scene-accent: #8fb3e0;
  color: var(--scene-text);
}

.scene-player__eyebrow {
  margin: 0 0 var(--space-1);
  color: var(--scene-muted);
  filter: drop-shadow(0 1px 10px rgb(0 0 0 / 60%));
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.04em;
}

.scene-player__title {
  margin: 0;
  filter: drop-shadow(0 2px 14px rgb(0 0 0 / 62%));
  font-family: var(--font-serif);
  font-size: clamp(24px, 3vw, var(--font-size-xl));
  letter-spacing: 0.05em;
}

.scene-player__controls {
  display: flex;
  flex-shrink: 0;
  align-items: center;
  gap: var(--space-3);
}

.layer-badge {
  padding: var(--space-1) var(--space-3);
  border: 1px solid rgb(255 255 255 / 24%);
  border-radius: 999px;
  background: rgb(10 13 20 / 46%);
  backdrop-filter: blur(6px);
  color: #e8e6de;
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  white-space: nowrap;
}

.mute-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 36px;
  height: 36px;
  padding: 0;
  border: 1px solid rgb(255 255 255 / 24%);
  border-radius: var(--radius-md);
  background: rgb(10 13 20 / 46%);
  backdrop-filter: blur(6px);
  color: #e8e6de;
  white-space: nowrap;
  cursor: pointer;
  transition: border-color 0.2s ease;
}

.mute-button:hover {
  border-color: var(--scene-accent);
}

.mute-button--muted {
  color: rgb(232 230 222 / 55%);
}

/* 选项延迟浮现：台词结束后才出现，不与正文抢焦点 */
.stage :deep(.choice-list) {
  animation: choice-rise 0.5s ease 0.35s both;
}

@keyframes choice-rise {
  from {
    opacity: 0;
    transform: translateY(14px);
  }

  to {
    opacity: 1;
    transform: translateY(0);
  }
}

/* 灯光渐暗黑场 / 声音骤停闪黑 */
.scene-blackout {
  position: fixed;
  inset: 0;
  z-index: 30;
  background: #05060a;
  opacity: 0;
  pointer-events: none;
  transition: opacity 0.85s ease;
}

.scene-blackout--flash {
  z-index: 35;
  transition: opacity 0.16s ease;
}

.scene-blackout--active {
  opacity: 1;
}

.workbench-progress {
  position: relative;
  z-index: 1;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-3);
  max-width: var(--page-max-width);
  margin: var(--space-4) auto 0;
  padding: var(--space-3) var(--space-4);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--scene-surface) 70%, transparent);
}

.workbench-progress__label {
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.08em;
}

.workbench-progress__list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2) var(--space-4);
  margin: 0;
  padding: 0;
  list-style: none;
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.progress-pip {
  display: inline-flex;
  align-items: center;
  gap: var(--space-2);
  color: var(--scene-muted);
}

.progress-pip__dot {
  width: 8px;
  height: 8px;
  border: 1px solid var(--scene-border);
  border-radius: 50%;
  background: transparent;
}

.progress-pip--done {
  color: var(--scene-text);
}

.progress-pip--done .progress-pip__dot {
  border-color: var(--scene-accent);
  background: var(--scene-accent);
}

.scene-player__loading {
  position: relative;
  z-index: 1;
  max-width: var(--page-max-width);
  margin: var(--space-7) auto;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  text-align: center;
}

.scene-player__header, .workbench-progress, .scene-player__layout {
  width: 100%;
}

.scene-player__layout {
  min-height: 0;
  grid-template-rows: minmax(0, 1fr);
  flex: 1;
  position: relative;
  z-index: 1;
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: var(--space-5);
  align-items: start;
  max-width: var(--page-max-width);
  margin: var(--space-5) auto 0;
}

/* 全屏舞台旁白：临时收起线索册，背景字幕居中，不改变用户的折叠偏好 */
.scene-player__layout--cinematic {
  grid-template-columns: minmax(0, 1fr);
}

.scene-player__layout--cinematic .scene-player__book {
  width: 0;
  opacity: 0;
  pointer-events: none;
}

/* 线索册折叠容器：宽度过渡，折叠后舞台占满整行 */
.scene-player__book {
  contain: size;
  align-self: stretch;
  width: 330px;
  overflow: hidden;
  opacity: 1;
  transition:
    width 0.45s ease,
    opacity 0.3s ease;
}

.scene-player__book--collapsed {
  width: 0;
}

.book-toggle {
  position: relative;
  width: auto;
  gap: 6px;
  padding: 0 12px;
}

.history-toggle[aria-expanded='true'] {
  border-color: var(--scene-accent);
  background: rgb(169 198 239 / 16%);
  color: #f4f7fc;
}

.book-toggle__badge {
  position: absolute;
  top: -6px;
  right: -6px;
  min-width: 18px;
  height: 18px;
  padding: 0 4px;
  border-radius: 999px;
  background: var(--color-warning);
  color: #fff;
  font-family: var(--font-mono);
  font-size: 11px;
  line-height: 18px;
  text-align: center;
}

.stage {
  position: relative;
  display: flex;
  flex-direction: column;
  justify-content: safe flex-end;
  overflow-y: auto;
  gap: var(--space-3);
  min-height: 0;
  align-self: stretch;
}

/* 立绘的旋转、呼吸和进出场动画不参与内容滚动范围计算。 */
.stage__art {
  position: absolute;
  inset: 0;
  overflow: clip;
  pointer-events: none;
}

.stage > :where(:not(.stage__art, .stage-narration)) {
  flex-shrink: 0;
  z-index: 1;
}

.stage__cue {
  margin-bottom: auto;
  z-index: 2;
  display: flex;
  align-items: baseline;
  gap: var(--space-2);
  padding: var(--space-2) var(--space-3);
  border: 1px solid rgb(255 255 255 / 16%);
  border-left: 2px solid var(--scene-accent);
  border-radius: var(--radius-md);
  background: rgb(10 13 20 / 52%);
  backdrop-filter: blur(6px);
  color: #e6e2d6;
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.stage__cue-tag {
  flex-shrink: 0;
  color: var(--scene-accent);
  letter-spacing: 0.16em;
}

.scene-player__aside {
  height: 100%;
  overflow-y: auto;
  padding: var(--space-4);
  border: 1px solid rgb(255 255 255 / 14%);
  border-radius: var(--radius-lg);
  backdrop-filter: blur(8px);
  /* 档案玻璃板：线索册固定为浅色文字环境，不再随层变量变化 */
  --scene-text: #e8e6de;
  --scene-muted: rgb(232 230 222 / 62%);
  --scene-border: rgb(232 230 222 / 20%);
  --scene-surface: rgb(22 27 38 / 58%);
  --scene-accent: #8fb3e0;
  background: linear-gradient(160deg, rgb(27 36 52 / 94%), rgb(11 16 25 / 93%));
}

.checkpoint-card,
.finish-card {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  min-height: 300px;
  padding: var(--space-6);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-lg);
  background: var(--scene-surface);
  box-shadow: var(--scene-card-shadow);
}

.checkpoint-card__eyebrow,
.finish-card__eyebrow {
  margin: 0;
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.18em;
}

.checkpoint-card__title,
.finish-card__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.04em;
}

.checkpoint-card__text,
.finish-card__text {
  margin: 0;
  color: var(--scene-text);
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  line-height: 1.9;
}

.checkpoint-card__time {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-mono);
  font-size: var(--font-size-sm);
}

.primary-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  align-self: flex-start;
  min-height: 44px;
  margin-top: auto;
  padding: 0 var(--space-5);
  border: 1px solid var(--scene-accent);
  border-radius: var(--radius-md);
  background: var(--scene-accent);
  color: var(--scene-button-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
  text-decoration: none;
  transition:
    filter 0.2s ease,
    transform 0.2s ease;
}

.primary-button:hover {
  filter: brightness(0.94);
  transform: translateY(-1px);
}

.primary-button:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 3px;
}

.finish-card__actions {
  display: flex;
  gap: var(--space-3);
  margin-top: auto;
}

.scene-toast {
  position: fixed;
  right: var(--space-5);
  bottom: var(--space-5);
  z-index: 20;
  max-width: min(360px, calc(100vw - var(--space-6)));
  padding: var(--space-3) var(--space-4);
  border: 1px solid color-mix(in srgb, var(--color-mind-text) 22%, transparent);
  border-radius: var(--radius-md);
  background: var(--color-mind-bg);
  color: var(--color-mind-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  text-align: left;
  box-shadow: 0 10px 28px rgb(0 0 0 / 22%);
  cursor: pointer;
}

.toast-enter-active,
.toast-leave-active {
  transition:
    opacity 0.25s ease,
    transform 0.25s ease;
}

.toast-enter-from,
.toast-leave-to {
  opacity: 0;
  transform: translateY(8px);
}

.scene-player__book-scrim {
  display: none;
}

@media (max-width: 960px) {
  .scene-player {
    display: flex;
    flex-direction: column;
    height: 100vh;
    height: 100dvh;
    min-height: 0;
    overflow: hidden;
    padding: var(--space-3) var(--space-3) var(--space-2);
  }

  .scene-player__header,
  .workbench-progress {
    flex: none;
  }

  .scene-player__layout {
    position: relative;
    flex: 1;
    align-self: stretch;
    width: 100%;
    min-height: 0;
    overflow: hidden;
    /* 覆盖桌面端的左右 auto 居中：flex 纵向布局里 auto 横向 margin 会把宽度收缩成内容宽 */
    margin: var(--space-3) 0 0;
    grid-template-columns: minmax(0, 1fr);
  }

  .stage {
    height: 100%;
    min-height: 0;
    /* 内容较短时沿用底部对白布局；内容超高时从顶部开始排布，避免 flex-end 把标题和前半段挤出可滚动区域。 */
    justify-content: flex-start;
    justify-content: safe flex-end;
    overflow-x: hidden;
    overflow-y: auto;
    overscroll-behavior: contain;
    -webkit-overflow-scrolling: touch;
  }

  /* 线索册变为舞台区内的右侧覆盖抽屉（位于 header 下方），不再与舞台纵向堆叠 */
  .scene-player__book,
  .scene-player__book--collapsed,
  .scene-player__layout--cinematic .scene-player__book {
    position: absolute;
    top: 0;
    right: 0;
    bottom: 0;
    z-index: 60;
    width: min(86vw, 380px);
    max-width: 86vw;
    opacity: 1;
    pointer-events: auto;
    transform: translateX(104%);
    transition: transform 0.28s ease;
  }

  .scene-player__book--mobile-open {
    transform: translateX(0);
  }

  .scene-player__aside {
    position: static;
    height: 100%;
    max-height: 100%;
    overflow-y: auto;
    -webkit-overflow-scrolling: touch;
  }

  .scene-player__book-scrim {
    display: block;
    position: absolute;
    inset: 0;
    z-index: 50;
    background: rgb(5 7 12 / 54%);
    opacity: 0;
    pointer-events: none;
    transition: opacity 0.25s ease;
  }

  .scene-player__book-scrim--show {
    opacity: 1;
    pointer-events: auto;
  }
}

@media (max-width: 700px) {
  .scene-player__header { flex-wrap: wrap; gap: 6px; padding: 8px 10px; }
  .scene-player__heading { width: 100%; }
  .scene-player__title { font-size: 19px; line-height: 1.4; }
  .scene-player__eyebrow { font-size: 12px; margin: 0; line-height: 1.5; }
  .scene-player__controls { width: 100%; gap: 5px; flex-wrap: nowrap; }
  .book-toggle, .scene-player__controls :deep(.back-button) {
    gap: 4px;
    padding: 0 8px;
    font-size: 13px;
  }
  .layer-badge { flex: none; margin-left: auto; padding: 2px 5px; font-size: 12px; }
}

/* 360–375 宽的小屏：按钮行再收 2–3px，避免层标签被挤出视口 */
@media (max-width: 400px) {
  .scene-player__controls { gap: 4px; }
  .book-toggle, .scene-player__controls :deep(.back-button) { padding: 0 7px; }
  .layer-badge { padding: 2px 4px; }
}

/* 320–340 宽的旧小屏：文字按钮只留文字，避免按钮行横向溢出 */
@media (max-width: 340px) {
  .book-toggle > svg, .scene-player__controls :deep(.back-button__icon) { display: none; }
}
@media (max-height: 500px) {
  .scene-player { padding: 5px 10px; }
  .scene-player__header { padding: 4px 8px; gap: 4px; }
  .scene-player__eyebrow { display: none; }
  .scene-player__title { font-size: 17px; }
  .scene-player__heading, .scene-player__controls { width: auto; }
  .scene-player__layout { margin-top: 6px; }
}

.scene-player { overflow: clip; }
.stage, .scene-player__aside {
  overflow-x: hidden;
  overscroll-behavior: contain;
  scrollbar-width: thin;
  scrollbar-color: transparent transparent;
}
.stage:hover, .scene-player__aside:hover,
.scene-player__layout:not(:hover) :is(.stage, .scene-player__aside):focus-within {
  scrollbar-color: rgb(196 211 232 / 45%) transparent;
}
.stage[inert] { overflow: hidden; }
@media (forced-colors: active) {
  .stage, .scene-player__aside { scrollbar-color: auto; }
}

.scene-player.scene-player--full {
  padding: 0;
}
.scene-player.scene-player--full .scene-player__header {
  display: none;
}
.scene-player[data-vignette] .scene-player__layout { margin-top: 0; max-width: none; }
.scene-player[data-vignette] .stage__art { z-index: 0; }
.book-toggle:disabled { opacity: .45; cursor: default; }
@media (prefers-reduced-motion: reduce) {
  .stage :deep(.choice-list) { animation: none; }
}
.scene-player[data-vignette="umbrella"] .stage :deep(.dialogue-box) {
  min-height: 0;
}
@media (max-height: 480px) and (min-width: 620px) {
  [data-scene="scene_00_prologue"] .stage :deep(.choice-option) { padding: 8px 12px; }
  [data-scene="scene_00_prologue"] .stage :deep(.choice-list__options) { grid-template-columns: repeat(2, minmax(0, 1fr)); }
}
</style>
