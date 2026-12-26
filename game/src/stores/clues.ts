import { defineStore } from 'pinia'

export const useCluesStore = defineStore('clues', {
  state: () => ({
    unlockedIds: [] as string[],
  }),
  getters: {
    hasClue: (state) => (clueId: string) => state.unlockedIds.includes(clueId),
  },
  actions: {
    unlock(clueId: string) {
      if (!this.unlockedIds.includes(clueId)) {
        this.unlockedIds.push(clueId)
      }
    },
    setClues(clueIds: readonly string[]) {
      this.unlockedIds = [...clueIds]
    },
    reset() {
      this.unlockedIds = []
    },
  },
})
