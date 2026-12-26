<script setup lang="ts">
import type { NarrationNode } from '@/systems/narrative/sceneLoader'
import umbrella from '@assets/images/obj/obj_umbrella_broken.webp'
import aqing from '@assets/images/char/char_aqing_nervous.webp'

defineProps<{ phase: NonNullable<NarrationNode['vignette']> }>()
</script>

<template>
  <div class="first-art" :data-phase="phase" aria-hidden="true">
    <svg v-if="phase === 'cup' || phase === 'watch'" viewBox="0 0 240 180"
      fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round">
      <g v-if="phase === 'cup'">
        <path d="M48 69 Q53 132 95 138 H132 Q172 130 177 69 M48 69 Q48 55 139 59 L144 67 151 60 Q179 62 177 69 Q169 84 77 78 Q48 76 48 69 M176 80 C221 59 209 117 159 116 M43 136 Q106 151 186 135 M65 147 Q110 156 167 147"/>
        <path class="steam" d="M92 49 C106 35 77 30 95 14 M118 44 C136 31 107 20 128 6"/>
      </g>
      <g v-else>
        <circle cx="120" cy="103" r="65"/><circle cx="120" cy="103" r="60" opacity=".4"/>
        <circle cx="120" cy="18" r="12"/><path d="M114 38 V28 H126 V38 M92 84 L120 103 149 66"/>
        <path v-for="i in 12" :key="i" d="M120 49 V55" :transform="'rotate(' + i*30 + ' 120 103)'"/>
        <circle cx="120" cy="103" r="3" fill="currentColor"/>
      </g>
    </svg>
    <img v-if="['rain','umbrella','shadow','shape'].includes(phase)" class="umbrella" :src="umbrella" alt="">
    <img v-if="phase === 'shadow' || phase === 'shape'" class="figure" :src="aqing" alt="">
  </div>
</template>

<style scoped>
.first-art {
  position: absolute;
  inset: 0;
  background: radial-gradient(ellipse at 50% 36%, #293441, #090e17 72%);
  color: #ecd2a4;
  transition: background-color .6s;
  overflow: hidden;
}
[data-phase="dark"] { background: #050609; }
[data-phase="case"] {
  background: radial-gradient(ellipse at center, #1c2028e6, #050811fa);
}
[data-phase="threshold"] { background: linear-gradient(90deg, #070c17b8, transparent); }
.first-art:is([data-phase="umbrella"],[data-phase="shadow"],[data-phase="shape"]) {
  background: radial-gradient(ellipse at 50% 34%, #ffdb8b33, #020714a8 82%);
}
svg, img {
  position: absolute;
  left: 50%;
  top: 33%;
  translate: -50% -50%;
  object-fit: contain;
  width: min(68%, 440px);
  height: 52%;
  animation: emerge 1s ease both;
}
svg { width: min(48%, 265px); height: 32%; filter: drop-shadow(0 0 14px #ffc27766); }
.steam { animation: drift 3s infinite ease-in-out; }
.umbrella { filter: drop-shadow(0 15px 14px #040913aa); transition: .85s; }
[data-phase="rain"] .umbrella { filter: sepia(.3) drop-shadow(0 0 30px #b7d6ff36); }
:is([data-phase="shape"],[data-phase="shadow"]) .umbrella {
  left: 27%; top: 53%; width: 35%; height: 29%;
}
.figure {
  top: 42%; left: 59%; height: 82%; width: 64%;
  transform-origin: bottom center;
  filter: drop-shadow(0 0 22px #ffe0aa55);
  transition: filter 1.2s;
}
[data-phase="shadow"] .figure {
  filter: brightness(0) blur(5px) opacity(.74);
  animation: rise 1.4s ease-out both;
}
@keyframes rise { from { opacity: 0; transform: scaleY(.16) skewX(-24deg); } }
@keyframes emerge { from { opacity: 0; transform: translateY(8px); } }
@keyframes drift { 50% { opacity: .28; transform: translateY(-6px); } }
@media (prefers-reduced-motion: reduce) {
  .first-art, .first-art * { animation: none !important; transition: none !important; }
}
</style>
