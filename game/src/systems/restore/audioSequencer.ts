export interface AudioSequenceStep {
  audio_id: string
  play_after?: string
}

/**
 * 按 play_after 依赖整理声音卡播放顺序。
 * 无依赖关系的卡片保持原相对顺序；循环依赖、重复卡或指向不存在的卡会抛错。
 */
export function buildAudioSequence(
  steps: readonly AudioSequenceStep[],
): AudioSequenceStep[] {
  const byId = new Map<string, AudioSequenceStep>()
  for (const step of steps) {
    if (byId.has(step.audio_id)) {
      throw new Error(`重复的音频卡：${step.audio_id}`)
    }
    byId.set(step.audio_id, step)
  }

  const ordered: AudioSequenceStep[] = []
  const visited = new Set<string>()
  const visiting = new Set<string>()

  const visit = (step: AudioSequenceStep) => {
    if (visited.has(step.audio_id)) {
      return
    }
    if (visiting.has(step.audio_id)) {
      throw new Error(`音频播放顺序存在循环依赖：${step.audio_id}`)
    }
    visiting.add(step.audio_id)

    if (step.play_after) {
      const dependency = byId.get(step.play_after)
      if (!dependency) {
        throw new Error(
          `音频卡 ${step.audio_id} 的 play_after 指向不存在的卡：${step.play_after}`,
        )
      }
      visit(dependency)
    }

    visiting.delete(step.audio_id)
    visited.add(step.audio_id)
    ordered.push(step)
  }

  for (const step of steps) {
    visit(step)
  }

  return ordered
}
