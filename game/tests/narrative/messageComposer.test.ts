import { describe, expect, it } from 'vitest'
import {
  composeMessage,
  getDefaultMessageCombo,
  orderMessageModules,
  resolveMessageReply,
} from '@/systems/content/messageCatalog'

describe('消息拼句器数据与拼合逻辑', () => {
  it('提供附录三的七个模块与默认推荐组合 ①+④+⑤', () => {
    expect(orderMessageModules(getDefaultMessageCombo())).toEqual([
      'cancel_pickup',
      'soup',
      'phone_call',
    ])
    expect(composeMessage(getDefaultMessageCombo())).toBe(
      '今天我不去南站接你了。锅里有汤，到家先喝一碗。到了给我打个电话。',
    )
  })

  it('拼合顺序始终按模块 ①–⑦ 规范排序', () => {
    expect(composeMessage(['phone_call', 'soup', 'cancel_pickup'])).toBe(
      '今天我不去南站接你了。锅里有汤，到家先喝一碗。到了给我打个电话。',
    )
  })

  it('常见组合返回对应的小满回复', () => {
    expect(resolveMessageReply(['cancel_pickup', 'soup', 'phone_call']).reply).toBe(
      '好。你坐着等，别一直站在窗边。',
    )
    expect(resolveMessageReply(['cancel_pickup']).reply).toBe('？／行，知道了。')
    expect(
      resolveMessageReply(['cancel_pickup', 'injury_reason', 'recheck']).reply,
    ).toContain('早说啊')
    expect(resolveMessageReply(['cancel_pickup', 'showing_weakness']).reply).toContain(
      '我不是生你气',
    )
  })

  it('包含模块 ⑦ 且没有完全匹配时返回邀请悬置的回复', () => {
    const reply = resolveMessageReply(['cancel_pickup', 'invite_shop'])
    expect(reply.reply).toBe('去修伞店干嘛？伞怎么了？')
  })

  it('没有匹配的小满回复时使用 default_reply', () => {
    const reply = resolveMessageReply(['soup', 'phone_call'])
    expect(reply.label).toBe('自定义组合')
    expect(reply.reply).toBe('（小满没有立刻回复。）')
  })
})
