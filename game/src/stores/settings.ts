import { defineStore } from 'pinia'

export const useSettingsStore = defineStore('settings', {
  state: () => ({
    musicVolume: 0.6,
    sfxVolume: 0.8,
    ambientVolume: 0.6,
    voiceVolume: 0.85,
    voiceEnabled: true,
    muted: false,
    /** 线索册折叠状态：折叠后舞台区占满整行 */
    clueBookCollapsed: false,
  }),
  actions: {
    setMuted(muted: boolean) {
      this.muted = muted
    },
    toggleClueBook() {
      this.clueBookCollapsed = !this.clueBookCollapsed
    },
  },
})
