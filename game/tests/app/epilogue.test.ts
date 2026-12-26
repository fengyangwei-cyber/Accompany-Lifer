import { describe, it, expect } from 'vitest'
import { existsSync } from 'node:fs'
import { resolve } from 'node:path'
import { createPinia } from 'pinia'
import { mount } from '@vue/test-utils'
import EpilogueFilm from '@/components/ending-card/EpilogueFilm.vue'
import { epilogueFor } from '@/systems/endings/epilogue'
import type { EndingResolution } from '@/systems/endings/endingResolver'

const routes = [
  ['ending_01', 'informed', 'pace'],
  ['ending_01', 'unknowing', 'knee'],
  ['ending_02_b1', 'b1', 'whisper'],
  ['ending_02_b2', 'b2', 'spoon'],
  ['ending_03', 'standard', 'end'],
  ['ending_04', 'standard', 'wait'],
] as const

describe('尾声试映', () => {
  for (const [ending_id, variant, final] of routes) {
    it(ending_id + ' / ' + variant + ' 可暂停、互动、重播，保留原判定', async () => {
      const result: EndingResolution = {
        ending_id, variant, archive_notes: [], requires_confirmation: false,
        ending_text_key: '', unlocked_gallery: '',
      }
      const before = JSON.stringify(result)
      const shots = epilogueFor(result)
      expect(shots.at(-1)?.id).toBe(final)
      expect(shots.some(s => s.action)).toBe(true)
      const wrapper = mount(EpilogueFilm, {
        props: { result, title: '结局三・《试映》', preview: true },
        global: { plugins: [createPinia()] },
      })
      try {
        await wrapper.get('.tools button').trigger('click')
        expect(wrapper.find('.resume').exists()).toBe(true)
        await wrapper.get('.resume').trigger('click')
        for (const shot of shots) {
          expect(wrapper.get('.line').text()).toBe(shot.text)
          if (shot.speaker) {
            expect(existsSync(resolve('public/audio/epilogue', shot.id + '.mp3'))).toBe(true)
          }
          if (shot.action) {
            await wrapper.get('.next').trigger('click')
            expect(wrapper.get('.action').text()).toBe(shot.action)
            await wrapper.get('.action').trigger('click')
          } else {
            await wrapper.get('.next').trigger('click')
          }
        }
        expect(wrapper.get('.farewell h1').text()).toBe('试映')
        await wrapper.get('.links button').trigger('click')
        expect(wrapper.get('.line').text()).toBe(shots[0]!.text)
        expect(JSON.stringify(result)).toBe(before)
      } finally {
        wrapper.unmount()
      }
    })
  }
})
