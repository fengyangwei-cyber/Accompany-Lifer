import shots from '@content/data/epilogue.json'
import type { EndingResolution } from './endingResolver'

type Shot = keyof typeof shots
type Cue = [Shot, number, string?]

export function epilogueFor(result: Pick<EndingResolution, 'ending_id' | 'variant'>) {
  const childhood: Cue[] = [['school', 4.6], ['dry', 4.2]]
  const paths: Record<EndingResolution['ending_id'], Cue[]> = {
    ending_01: result.variant === 'informed'
      ? [...childhood, ['station', 4], ['step', 4, '挽紧他的胳膊'], ['walk', 5.5], ['pace', 6]]
      : [...childhood, ['phone', 5.5, '等一等他'], ['reach', 4.6], ['knee', 6]],
    ending_02_b1: [['waiting', 5], ['return', 4], ['cover', 4, '把毯角掖好'], ['awake', 3.2], ['whisper', 6]],
    ending_02_b2: [['scared', 5.8], ['stuck', 5.5, '把毯子往上拉一点'], ['warm', 5.3], ['spoon', 7]],
    ending_03: [...childhood, ['ask', 4.3], ['next', 6.5, '握住爸爸的手臂'], ['want', 3.6],
      ['truth', 5], ['close', 4, '把伞挪回两人中间'], ['side', 3.2], ['end', 7]],
    ending_04: [['glass', 5], ['empty', 5.5], ['pot', 5.3], ['keep', 5.5, '为他们留一盏灯'], ['light', 3], ['wait', 6.5]],
  }
  return paths[result.ending_id].map(([id, seconds, action]) => ({
    id, ...shots[id], seconds, action,
  }))
}

export const farewell = {
  ending_01: '主理人，你听。下台阶的时候，他们的脚步声慢慢合在一起了。',
  ending_02_b1: '主理人，他应的那一声，我听见了。',
  ending_02_b2: '主理人，她掖毯子的手，和他当年替她撑伞的手，好像啊。',
  ending_03: '主理人，刚才那一小段路，我真想让他们再走久一点。',
  ending_04: '主理人，今晚我守着灯。万一有人回来取伞呢。',
}
