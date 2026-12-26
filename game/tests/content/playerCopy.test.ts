import { describe, expect, it } from 'vitest'
import {
  isMechanicCopy,
  visibleChoicePrompt,
  visibleNodeHint,
  visibleOptionNote,
} from '@/systems/content/playerCopy'

describe('玩家文案过滤', () => {
  it('隐藏选项 note 中的好感度数值与变量名', () => {
    expect(visibleOptionNote('—— “你是不是吓坏了？” rapport_C +2')).toBe('')
    expect(visibleOptionNote('rapport_B +2')).toBe('')
    expect(visibleOptionNote('cognition +1；intervene -1')).toBe('')
  })

  it('隐藏结局跳转与降级指引', () => {
    expect(visibleOptionNote('→ 结局一《雨里照旧》（若未完成真相）')).toBe('')
    expect(visibleOptionNote('仍失败则降级结局二。')).toBe('')
    expect(visibleOptionNote('—— 进入 A 线《偏向她的一侧》')).toBe('')
  })

  it('隐藏线索 id、门槛与引擎字段', () => {
    expect(visibleOptionNote('需要线索：clue_C3 或 clue_B3')).toBe('')
    expect(visibleOptionNote('四条线索检查完毕后解锁')).toBe('')
    expect(visibleOptionNote('记录为 attitude，不锁后续内容')).toBe('')
  })

  it('隐藏流程策划语', () => {
    expect(visibleOptionNote('进入正式委托')).toBe('')
    expect(visibleOptionNote('追加追问，获得额外信息后再进入委托')).toBe('')
    expect(visibleOptionNote('自由选择，顺序不影响结果')).toBe('')
  })

  it('隐藏拼句默认答案', () => {
    expect(visibleNodeHint('默认推荐组合为模块①+④+⑤')).toBe('')
  })

  it('保留情境化的选项后果描述', () => {
    const note = '小满完全遮住，林国平右肩湿透，雨水顺着袖子往下滴。'
    expect(visibleOptionNote(note)).toBe(note)
  })

  it('hint 保留友好的操作引导，只过滤强机制信息', () => {
    expect(visibleNodeHint('把伞倾向哪一侧？可反复尝试，没有完美位置。')).toBe(
      '把伞倾向哪一侧？可反复尝试，没有完美位置。',
    )
    expect(visibleNodeHint('记录 rapport_C（小满见面意愿）。')).toBe('')
    // 无编号、无数值的软引导保留（仅提示选择有影响，不泄露具体结局）
    expect(visibleNodeHint('决定进入哪条调查线；不同组合会改变结局方向。')).toBe(
      '决定进入哪条调查线；不同组合会改变结局方向。',
    )
  })

  it('清洗选项组标题里的开发编号', () => {
    expect(visibleChoicePrompt('选择 1-1')).toBe('')
    expect(visibleChoicePrompt('选择 2-1：先检查哪里？')).toBe('先检查哪里？')
    expect(visibleChoicePrompt('选择 A-1：伞的偏向')).toBe('伞的偏向')
    // 不含编号的正常标题原样保留
    expect(visibleChoicePrompt('最终行动选择')).toBe('最终行动选择')
    expect(visibleChoicePrompt(undefined)).toBe('')
  })

  it('空值安全', () => {
    expect(visibleOptionNote(undefined)).toBe('')
    expect(visibleOptionNote('')).toBe('')
    expect(visibleNodeHint(null)).toBe('')
    expect(visibleChoicePrompt(null)).toBe('')
    expect(isMechanicCopy(null)).toBe(false)
  })
})
