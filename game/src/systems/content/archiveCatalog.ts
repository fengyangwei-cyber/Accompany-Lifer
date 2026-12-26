import archiveJson from '@content/data/archive.json'

export interface ArchiveContent {
  title: string
  subtitle: string
  second_run_guide: string
  second_run_note: string
  locked_clue_hint: string
}

export const archiveContent = archiveJson as unknown as ArchiveContent
