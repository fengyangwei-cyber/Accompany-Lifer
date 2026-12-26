/**
 * 玩家可见文案过滤。
 *
 * 场景 JSON 的 option.note / node.hint 同时承担了策划备注与玩家提示两种职责，
 * 其中混有好感度数值、变量名、结局跳转、线索 id 等开发信息。
 * UI 层通过这里的纯函数把“机制注释”挡在玩家视野之外；
 * 原始数据仍保留在 JSON 中，不影响引擎判定与策划查阅。
 */

/** 强机制信号：数值增减、变量名、结局/分支指引、线索门槛、字段名、默认答案等。 */
const MECHANIC_PATTERNS: RegExp[] = [
  // 变量名 / 状态键
  /rapport_[abc]/i,
  /cognition/i,
  /intervene/i,
  /truth_level/i,
  /message_modules?/i,
  /repair_style/i,
  /final_action/i,
  /invite_retry/i,
  /\battitude\b/i,
  // 好感度 / 认知度增减，如 +2、-1、+0
  /[+-]\s*\d+\b/,
  // 结局编号与跳转指引（含“→ 结局一”“降级到结局二”“进入 A 线”）
  /结局[一二三四五1-5]/,
  /降级[^\n。]{0,6}结局/,
  /→\s*(结局|进入)/,
  /进入\s*[ABC]\s*线/,
  // 线索 id 与门槛说明
  /clue_[a-z0-9_]+/i,
  /需要线索|缺少线索|线索不足|未取得线索|线索门槛/,
  // 引擎字段 / 存档术语
  /add_clues|next_scene|done_when|next_node|checkpoint/i,
  // 拼句玩法的默认答案（直接给模块组合）
  /默认推荐(组合)?|推荐组合为|默认组合为/,
  /模块\s*[①②③④⑤⑥⑦⑧⑨⑩]\s*[+＋]/,
]

/** 仅用于选项 note 的流程策划语（hint 中同类软引导可保留）。 */
const DEV_NOTE_PATTERNS: RegExp[] = [
  /进入正式委托/,
  /追加追问/,
  /获得额外信息后/,
  /可继续选择/,
  /顺序不影响结果/,
  /不锁后续/,
  /自由选择[，,]?顺序/,
  /四条线索检查完毕后/,
  /检查完毕后解锁/,
]

function matchesAny(text: string, patterns: RegExp[]): boolean {
  return patterns.some((pattern) => pattern.test(text))
}

/** 判断一段 note/hint 是否为不应直接展示给玩家的机制注释。 */
export function isMechanicCopy(text: string | null | undefined): boolean {
  if (!text) {
    return false
  }
  return matchesAny(text, MECHANIC_PATTERNS)
}

/** 选项下方小字：机制注释与流程策划语都隐藏；保留情境化的后果/氛围描述。 */
export function visibleOptionNote(note: string | null | undefined): string {
  if (!note) {
    return ''
  }
  if (isMechanicCopy(note) || matchesAny(note, DEV_NOTE_PATTERNS)) {
    return ''
  }
  return note.trim()
}

/**
 * 节点提示：只隐藏强机制信息（数值/变量/结局/线索 id/默认答案），
 * 保留“可反复尝试”“可按任意顺序”这类对玩家友好的操作引导。
 */
export function visibleNodeHint(hint: string | null | undefined): string {
  if (!hint) {
    return ''
  }
  if (isMechanicCopy(hint)) {
    return ''
  }
  return hint.trim()
}

/**
 * 选项组标题里的开发编号，如“选择 1-1”“选择 A-2：”。
 * 编号本身对玩家没有意义；去掉前缀后若仍有真实提问则保留提问。
 */
const CHOICE_PROMPT_CODE =
  /^\s*选择\s*[A-Za-z0-9]+(?:\s*[-–—]\s*[A-Za-z0-9]+)*\s*[：:．.、]?\s*/

/** 清洗选项组 prompt：纯编号标题返回空串（不渲染），带问题的保留问题正文。 */
export function visibleChoicePrompt(prompt: string | null | undefined): string {
  if (!prompt) {
    return ''
  }
  return prompt.replace(CHOICE_PROMPT_CODE, '').trim()
}
