import messageJson from '@content/data/message_modules.json'

export interface MessageModule {
  id: string
  index: string
  text: string
  meaning: string
}

export interface MessageReplyRule {
  combo: string[]
  label: string
  reply: string
  note: string
}

export interface MessageCatalog {
  modules: MessageModule[]
  default_combo: string[]
  default_reply: string
  replies: MessageReplyRule[]
}

const catalog = messageJson as unknown as MessageCatalog
const moduleMap = new Map(catalog.modules.map((item) => [item.id, item]))

export function listMessageModules(): readonly MessageModule[] {
  return catalog.modules
}

export function getMessageModule(moduleId: string): MessageModule | undefined {
  return moduleMap.get(moduleId)
}

export function getDefaultMessageCombo(): string[] {
  return [...catalog.default_combo]
}

export function orderMessageModules(moduleIds: readonly string[]): string[] {
  const selected = new Set(moduleIds)
  return catalog.modules
    .filter((item) => selected.has(item.id))
    .map((item) => item.id)
}

export function composeMessage(moduleIds: readonly string[]): string {
  return orderMessageModules(moduleIds)
    .map((id) => moduleMap.get(id)?.text ?? '')
    .filter(Boolean)
    .join('')
}

export interface ResolvedMessageReply {
  label: string
  reply: string
  note: string
}

export function resolveMessageReply(moduleIds: readonly string[]): ResolvedMessageReply {
  const ordered = orderMessageModules(moduleIds)

  const exact = catalog.replies.find(
    (rule) =>
      rule.combo.length === ordered.length &&
      rule.combo.every((id, index) => id === ordered[index]),
  )
  if (exact) {
    return { label: exact.label, reply: exact.reply, note: exact.note }
  }

  if (ordered.includes('invite_shop')) {
    const inviteRule = catalog.replies.find(
      (rule) => rule.combo.length === 1 && rule.combo[0] === 'invite_shop',
    )
    if (inviteRule) {
      return { label: inviteRule.label, reply: inviteRule.reply, note: inviteRule.note }
    }
  }

  const subsetMatch = catalog.replies
    .filter((rule) => rule.combo.length > 0 && rule.combo.every((id) => ordered.includes(id)))
    .sort((a, b) => b.combo.length - a.combo.length)[0]
  if (subsetMatch) {
    return { label: subsetMatch.label, reply: subsetMatch.reply, note: subsetMatch.note }
  }

  return {
    label: '自定义组合',
    reply: catalog.default_reply,
    note: '不同组合会改变小满的回复与本结局的误解方向。',
  }
}
