<script setup lang="ts">
import { computed, ref } from 'vue'
import { getClue } from '@/systems/content/clueCatalog'
import { getRestorePuzzle } from '@/systems/content/restoreCatalog'
import type { EvaluationContext } from '@/systems/narrative/conditionEvaluator'
import { evaluateCondition } from '@/systems/narrative/conditionEvaluator'
import type { RestoreNode } from '@/systems/narrative/sceneLoader'
import type { RestoreSubmissionResult } from '@/stores/game'
import { useAudioStore } from '@/stores/audio'
import { useGameStore } from '@/stores/game'

const props = defineProps<{
  node: RestoreNode
}>()

const game = useGameStore()
const audio = useAudioStore()
const puzzle = computed(() => getRestorePuzzle(props.node.puzzle))
const isTruthStage = computed(() => props.node.stage === 'truth')

function initialSequence(): string[] {
  if (props.node.stage === 'truth') {
    return game.restoreState.played_audios.length > 0
      ? [...game.restoreState.played_audios]
      : [...puzzle.value.aqing_sequence]
  }
  const followedAqing = game.choicesMade.includes(
    'scene_04_restore.choice_4_1:follow_aqing',
  )
  return followedAqing ? [...puzzle.value.aqing_sequence] : []
}

const sequence = ref<string[]>(initialSequence())
const busy = ref(false)
const feedback = ref<RestoreSubmissionResult | null>(null)

const context = computed<EvaluationContext>(() => ({
  clues: game.clueIds,
  variables: game.variables,
  visitedScenes: game.visitedScenes,
  choicesMade: game.choicesMade,
}))

const cards = computed(() =>
  puzzle.value.sound_cards.map((card) => ({
    ...card,
    available:
      !card.trigger_conditions || evaluateCondition(card.trigger_conditions, context.value),
  })),
)

const cardMap = computed(() => new Map(cards.value.map((card) => [card.id, card])))
const maxSlots = computed(() => puzzle.value.correct_sequence.length)
const aqingRules = computed(() => puzzle.value.aqing_rules)

const slots = computed(() =>
  Array.from({ length: maxSlots.value }, (_, index) => {
    const cardId = sequence.value[index] ?? null
    return {
      position: index + 1,
      cardId,
      name: cardId ? (cardMap.value.get(cardId)?.name ?? cardId) : '',
      canMoveUp: index > 0,
      canMoveDown: index < sequence.value.length - 1,
    }
  }),
)

const solvedContradictions = computed(
  () =>
    new Set(
      puzzle.value.contradictions
        .filter((item) =>
          game.choicesMade.includes(`scene_04_restore.contradictions_hub:${item.id}`),
        )
        .map((item) => item.id),
    ),
)

const feedbackMessage = computed(() => {
  const result = feedback.value
  if (!result) {
    return ''
  }
  if (result.outcome === 'wrong') {
    const parts: string[] = []
    if (result.wrongPositions.length > 0) {
      parts.push(`第 ${result.wrongPositions.join('、')} 位的声音还不对`)
    }
    if (result.missingCards.length > 0) {
      parts.push(`还有 ${result.missingCards.length} 张声音卡没有放入播放顺序`)
    }
    if (result.extraCards.length > 0) {
      parts.push(`有 ${result.extraCards.length} 张卡不该出现在这段记忆里`)
    }
    return `这里的顺序仍有疑点：${parts.join('；')}。`
  }
  if (result.outcome === 'partial') {
    return '顺序对上了，但线索还不够完整。'
  }
  return '声音与线索都对上了。'
})

function addCard(cardId: string) {
  const card = cardMap.value.get(cardId)
  if (
    !card?.available ||
    sequence.value.includes(cardId) ||
    sequence.value.length >= maxSlots.value
  ) {
    return
  }
  sequence.value = [...sequence.value, cardId]
  feedback.value = null
  // 声音是证据的一部分：点卡即试听对应合成音效
  audio.playSoundCard(cardId)
}

function removeCard(index: number) {
  sequence.value = sequence.value.filter((_, current) => current !== index)
  feedback.value = null
}

function moveCard(index: number, direction: -1 | 1) {
  const target = index + direction
  if (target < 0 || target >= sequence.value.length) {
    return
  }
  const next = [...sequence.value]
  ;[next[index], next[target]] = [next[target]!, next[index]!]
  sequence.value = next
  feedback.value = null
}

function fillAqing() {
  sequence.value = [...puzzle.value.aqing_sequence]
  feedback.value = null
}

function clearSequence() {
  sequence.value = []
  feedback.value = null
}

async function handleSubmit() {
  if (busy.value || sequence.value.length === 0) {
    return
  }
  busy.value = true
  try {
    const result = await game.submitRestore(sequence.value)
    if (result && game.nodeId === props.node.id) {
      feedback.value = result
      // 顺序有误时停在还原板：把排入的声音按当前顺序连播一遍，
      // 让玩家用耳朵复核「声音顺序」这一证据维度
      audio.playSoundCardSequence(sequence.value)
    }
  } finally {
    busy.value = false
  }
}

async function handleSkip() {
  if (busy.value) {
    return
  }
  busy.value = true
  try {
    await game.skipRestore()
  } finally {
    busy.value = false
  }
}

function clueNames(clueIds: readonly string[]): string {
  return clueIds.map((clueId) => getClue(clueId)?.name ?? clueId).join('、')
}
</script>

<template>
  <section class="restore-board">
    <header class="restore-board__header">
      <div>
        <p class="restore-board__eyebrow">
          {{ isTruthStage ? '第二次还原・真相' : '第一次还原・阿倾的版本' }} ·
          {{ puzzle.title }}
        </p>
        <h2 class="restore-board__title">
          {{ isTruthStage ? '把声音放回真正发生的顺序' : '先按你记得的顺序摆一摆' }}
        </h2>
      </div>
      <p class="restore-board__counter">
        已排入 {{ sequence.length }} / {{ maxSlots }} 张声音卡
      </p>
    </header>

    <p v-if="feedback" class="restore-board__feedback" role="status">
      {{ feedbackMessage }}
    </p>

    <div class="restore-board__columns">
      <div class="restore-board__palette">
        <section class="card-group">
          <h3 class="card-group__title">声音卡</h3>
          <p class="card-group__hint">点击卡片，按你听到的顺序依次加入右侧播放序列。</p>
          <div class="sound-cards">
            <button
              v-for="card in cards"
              :key="card.id"
              type="button"
              class="sound-card"
              :class="{
                'sound-card--placed': sequence.includes(card.id),
                'sound-card--locked': !card.available,
              }"
              :disabled="!card.available || sequence.includes(card.id)"
              @click="addCard(card.id)"
            >
              <span class="sound-card__name">{{ card.name }}</span>
              <span class="sound-card__desc">
                {{
                  card.available
                    ? card.description
                    : '线索不足：还需要相应的证词或物证，才能在记忆里听见它。'
                }}
              </span>
              <span v-if="!card.available" class="sound-card__badge">线索不足</span>
              <span v-else-if="sequence.includes(card.id)" class="sound-card__badge">
                已排入
              </span>
            </button>
          </div>
        </section>

        <section class="card-group card-group--reference">
          <h3 class="card-group__title">人物立牌・物品卡・位置区</h3>
          <div class="reference-row">
            <span class="reference-row__label">人物立牌</span>
            <ul class="reference-row__list">
              <li v-for="standee in puzzle.standees" :key="standee.id" :title="standee.note">
                {{ standee.name }}
              </li>
            </ul>
          </div>
          <div class="reference-row">
            <span class="reference-row__label">物品卡</span>
            <ul class="reference-row__list">
              <li v-for="item in puzzle.items" :key="item.id" :title="item.note">
                {{ item.name }}
              </li>
            </ul>
          </div>
          <div class="reference-row">
            <span class="reference-row__label">位置区</span>
            <ul class="reference-row__list">
              <li
                v-for="location in puzzle.locations"
                :key="location.id"
                :title="location.note"
              >
                {{ location.name }}
              </li>
            </ul>
          </div>
        </section>
      </div>

      <div class="restore-board__timeline">
        <h3 class="card-group__title">播放顺序</h3>
        <ol class="timeline">
          <li
            v-for="slot in slots"
            :key="slot.position"
            class="timeline__slot"
            :class="{ 'timeline__slot--filled': Boolean(slot.cardId) }"
          >
            <span class="timeline__index">{{ String(slot.position).padStart(2, '0') }}</span>
            <template v-if="slot.cardId">
              <span class="timeline__name">{{ slot.name }}</span>
              <span class="timeline__actions">
                <button
                  type="button"
                  :disabled="!slot.canMoveUp"
                  @click="moveCard(slot.position - 1, -1)"
                >
                  上移
                </button>
                <button
                  type="button"
                  :disabled="!slot.canMoveDown"
                  @click="moveCard(slot.position - 1, 1)"
                >
                  下移
                </button>
                <button type="button" @click="removeCard(slot.position - 1)">移除</button>
              </span>
            </template>
            <span v-else class="timeline__empty">等待放入声音卡</span>
          </li>
        </ol>

        <div v-if="!isTruthStage" class="restore-board__guide">
          <h3 class="card-group__title">阿倾记得的顺序</h3>
          <ol class="guide-list">
            <li v-for="rule in aqingRules" :key="rule.step">
              <span class="guide-list__step">{{ rule.step }}</span>
              <span>
                <strong>{{ rule.title }}</strong>
                <span class="guide-list__desc">{{ rule.description }}</span>
              </span>
            </li>
          </ol>
        </div>

        <div v-else class="restore-board__guide">
          <h3 class="card-group__title">三处矛盾</h3>
          <ul class="contradiction-list">
            <li
              v-for="item in puzzle.contradictions"
              :key="item.id"
              :class="{ 'contradiction-list__item--solved': solvedContradictions.has(item.id) }"
            >
              <strong>{{ item.title }}</strong>
              <span>
                {{
                  solvedContradictions.has(item.id)
                    ? item.summary
                    : `需要线索：${clueNames(item.required_clues)}`
                }}
              </span>
            </li>
          </ul>
        </div>

        <div class="restore-board__actions">
          <button
            v-if="!isTruthStage"
            type="button"
            class="board-button"
            @click="fillAqing"
          >
            按阿倾的指引填入
          </button>
          <button type="button" class="board-button" @click="clearSequence">清空</button>
          <button
            v-if="isTruthStage"
            type="button"
            class="board-button"
            :disabled="busy"
            @click="handleSkip"
          >
            暂不重摆，带着疑问继续
          </button>
          <button
            type="button"
            class="board-button board-button--primary"
            :disabled="busy || sequence.length === 0"
            @click="handleSubmit"
          >
            播放这段记忆
          </button>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.restore-board {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-5);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-lg);
  background: var(--scene-surface);
  color: var(--scene-text);
  box-shadow: var(--scene-card-shadow);
}

.restore-board__header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-3);
}

.restore-board__eyebrow {
  margin: 0 0 var(--space-1);
  color: var(--scene-accent);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  letter-spacing: 0.12em;
}

.restore-board__title {
  margin: 0;
  font-family: var(--font-serif);
  font-size: var(--font-size-xl);
  letter-spacing: 0.04em;
}

.restore-board__counter {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  white-space: nowrap;
}

.restore-board__feedback {
  margin: 0;
  padding: var(--space-3) var(--space-4);
  border: 1px solid var(--scene-accent);
  border-radius: var(--radius-md);
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.restore-board__columns {
  display: grid;
  grid-template-columns: minmax(0, 1.05fr) minmax(0, 0.95fr);
  gap: var(--space-5);
  align-items: start;
}

.restore-board__palette,
.restore-board__timeline {
  display: grid;
  gap: var(--space-4);
}

.card-group {
  display: grid;
  gap: var(--space-2);
}

.card-group__title {
  margin: 0;
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-md);
  letter-spacing: 0.06em;
}

.card-group__hint {
  margin: 0;
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.sound-cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: var(--space-2);
}

.sound-card {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  padding: var(--space-3);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--scene-surface) 82%, transparent);
  color: var(--scene-text);
  font: inherit;
  text-align: left;
  transition:
    border-color 0.2s ease,
    transform 0.2s ease;
}

.sound-card:hover:not(:disabled) {
  border-color: var(--scene-accent);
  transform: translateY(-1px);
}

.sound-card:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 2px;
}

.sound-card--placed {
  border-color: var(--scene-accent);
  opacity: 0.55;
}

.sound-card--locked {
  cursor: not-allowed;
  border-style: dashed;
  opacity: 0.6;
}

.sound-card__name {
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  font-weight: 600;
}

.sound-card__desc {
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  line-height: 1.6;
}

.sound-card__badge {
  align-self: flex-start;
  padding: 2px var(--space-2);
  border-radius: 999px;
  background: var(--scene-accent);
  color: var(--scene-button-text);
  font-family: var(--font-sans);
  font-size: 12px;
}

.card-group--reference {
  padding-top: var(--space-3);
  border-top: 1px dashed var(--scene-border);
}

.reference-row {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: var(--space-2);
}

.reference-row__label {
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  min-width: 4.5em;
}

.reference-row__list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  margin: 0;
  padding: 0;
  list-style: none;
}

.reference-row__list li {
  padding: 2px var(--space-2);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-sm);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.timeline {
  display: grid;
  gap: var(--space-2);
  margin: 0;
  padding: 0;
  list-style: none;
}

.timeline__slot {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  min-height: 46px;
  padding: var(--space-2) var(--space-3);
  border: 1px dashed var(--scene-border);
  border-radius: var(--radius-md);
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.timeline__slot--filled {
  border-style: solid;
  border-color: var(--scene-accent);
  color: var(--scene-text);
}

.timeline__index {
  color: var(--scene-accent);
  font-family: var(--font-mono);
}

.timeline__name {
  font-family: var(--font-serif);
  font-size: var(--font-size-md);
  font-weight: 600;
}

.timeline__empty {
  opacity: 0.8;
}

.timeline__actions {
  display: flex;
  gap: var(--space-1);
  margin-left: auto;
}

.timeline__actions button {
  padding: 2px var(--space-2);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: 12px;
}

.timeline__actions button:disabled {
  cursor: not-allowed;
  opacity: 0.4;
}

.restore-board__guide {
  display: grid;
  gap: var(--space-2);
  padding-top: var(--space-3);
  border-top: 1px dashed var(--scene-border);
}

.guide-list,
.contradiction-list {
  display: grid;
  gap: var(--space-2);
  margin: 0;
  padding: 0;
  list-style: none;
}

.guide-list li {
  display: flex;
  gap: var(--space-2);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.guide-list__step {
  flex-shrink: 0;
  color: var(--scene-accent);
  font-family: var(--font-mono);
}

.guide-list__desc {
  display: block;
  color: var(--scene-muted);
}

.contradiction-list li {
  display: grid;
  gap: 2px;
  padding: var(--space-2) var(--space-3);
  border: 1px dashed var(--scene-border);
  border-radius: var(--radius-md);
  color: var(--scene-muted);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
}

.contradiction-list li strong {
  color: var(--scene-text);
  font-weight: 600;
}

.contradiction-list__item--solved {
  border-style: solid;
  border-color: var(--scene-accent);
}

.restore-board__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  margin-top: var(--space-2);
}

.board-button {
  min-height: 40px;
  padding: 0 var(--space-4);
  border: 1px solid var(--scene-border);
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--scene-text);
  font-family: var(--font-sans);
  font-size: var(--font-size-sm);
  transition: border-color 0.2s ease;
}

.board-button:hover:not(:disabled) {
  border-color: var(--scene-accent);
}

.board-button:focus-visible {
  outline: 2px solid var(--scene-accent);
  outline-offset: 2px;
}

.board-button:disabled {
  cursor: not-allowed;
  opacity: 0.45;
}

.board-button--primary {
  margin-left: auto;
  border-color: var(--scene-accent);
  background: var(--scene-accent);
  color: var(--scene-button-text);
  font-size: var(--font-size-md);
}

@media (max-width: 760px) {
  .restore-board__columns {
    grid-template-columns: 1fr;
  }

  .board-button--primary {
    margin-left: 0;
  }
}
</style>
