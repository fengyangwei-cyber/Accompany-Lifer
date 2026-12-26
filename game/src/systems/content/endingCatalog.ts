import type { EndingId } from '@/systems/endings/endingResolver'

export interface EndingVariantContent {
  label: string
  text: string[]
}

export interface EndingContent {
  id: EndingId
  order: number
  title: string
  variant_label?: string
  gallery_order: string
  gallery_name: string
  gallery_verdict: string
  gallery_anchor: string
  closing: string
  commission_record: string
  common_text?: string[]
  variants?: Record<string, EndingVariantContent>
  text?: string[]
  archive_hint?: string
  archive_guide?: string
}

const endingModules = import.meta.glob<EndingContent>('/content/endings/*.json', {
  eager: true,
  import: 'default',
})

export const endingCatalog: readonly EndingContent[] = Object.values(endingModules).sort((a, b) => {
  if (a.order !== b.order) {
    return a.order - b.order
  }
  return a.id.localeCompare(b.id)
})

const endingMap = new Map(endingCatalog.map((ending) => [ending.id, ending]))

export function getEndingContent(endingId: string): EndingContent | undefined {
  return endingMap.get(endingId as EndingId)
}

export function getEndingParagraphs(content: EndingContent, variant?: string): string[] {
  if (content.variants) {
    const selected = (variant && content.variants[variant]) || Object.values(content.variants)[0]
    return [...(content.common_text ?? []), ...(selected?.text ?? [])]
  }
  return content.text ?? []
}

export function getEndingVariantLabel(content: EndingContent, variant?: string): string {
  if (content.variants && variant && content.variants[variant]) {
    return content.variants[variant].label
  }
  if (content.variants) {
    return Object.values(content.variants)[0]?.label ?? ''
  }
  return content.variant_label ?? ''
}
