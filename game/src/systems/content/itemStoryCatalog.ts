import itemStoriesJson from '@content/data/item_stories.json'

export interface ItemStoryDetail {
  label: string
  text: string
}

export interface ItemStory {
  id: string
  order: string
  title: string
  object: string
  subtitle: string
  unlock_clue_id: string
  believed_title: string
  believed_text: string
  missed_title: string
  missed_text: string
  love_title: string
  love_text: string
  details: ItemStoryDetail[]
  repair_reflection: Record<'全新' | '保留旧痕', string>
}

const data = itemStoriesJson as unknown as { items: ItemStory[] }

export function listItemStories(): ItemStory[] {
  return data.items
}
