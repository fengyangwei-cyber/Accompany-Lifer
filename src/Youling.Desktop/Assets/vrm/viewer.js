import * as THREE from 'three';
import { GLTFLoader } from './runtime/loaders/GLTFLoader.js';
import { VRMLoaderPlugin } from './runtime/three-vrm.module.min.js';

const canvas = document.getElementById('stage');
const note = document.createElement('div');
note.style.cssText = 'position:fixed;left:50%;bottom:22px;transform:translateX(-50%);max-width:82%;padding:7px 13px;border-radius:12px;background:rgba(255,253,246,.92);color:#33483f;font:14px "Microsoft YaHei UI",sans-serif;box-shadow:0 4px 18px rgba(40,55,48,.16);display:none;text-align:center;pointer-events:none;';
document.body.appendChild(note);
const renderer = new THREE.WebGLRenderer({ canvas, alpha: true, antialias: true, preserveDrawingBuffer: true });
renderer.setClearColor(0x000000, 0);
renderer.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.05;

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(28, 1, 0.01, 100);
camera.position.set(0, 0.7, 2.55);
camera.lookAt(0, 0.58, 0);
scene.add(new THREE.HemisphereLight(0xfff8eb, 0x68766e, 2.5));
const key = new THREE.DirectionalLight(0xfff3dd, 2.2);
key.position.set(-1.6, 2.6, 2.2);
scene.add(key);
const fill = new THREE.DirectionalLight(0xcde5dc, 0.9);
fill.position.set(1.8, 1.2, -1.2);
scene.add(fill);

const effectCount = 28;
const effectGeometry = new THREE.BufferGeometry();
effectGeometry.setAttribute('position', new THREE.BufferAttribute(new Float32Array(effectCount * 3), 3));
const effectMaterial = new THREE.PointsMaterial({
  color: 0xf2d18b, size: 0.045, transparent: true, opacity: 0.82, depthWrite: false
});
const effectPoints = new THREE.Points(effectGeometry, effectMaterial);
effectPoints.visible = false;
scene.add(effectPoints);

const effectColors = {
  fish: 0x9bd8dc, dragon: 0xffd36f, abyss: 0xd6a6d8, cultivator: 0xb7d9c4,
  flame: 0xf6a45d, fox: 0xf0b2a2, robot: 0x9fd8e5, spirit: 0xe9d6ff
};
const state = { emotion: 'neutral', motion: 'breathe', speaking: false, effect: '' };
let vrm = null;
let modelBaseY = 0;
let modelBaseXRotation = 0;
let modelBaseYRotation = 0;
let lastTime = performance.now() / 1000;
let clock = 0;

function resize() {
  const width = Math.max(1, canvas.clientWidth);
  const height = Math.max(1, canvas.clientHeight);
  renderer.setSize(width, height, false);
  camera.aspect = width / height;
  camera.updateProjectionMatrix();
}
window.addEventListener('resize', resize);
resize();

function disposeModel() {
  if (!vrm) return;
  scene.remove(vrm.scene);
  vrm.scene.traverse(object => {
    if (object.geometry) object.geometry.dispose();
    const materials = Array.isArray(object.material) ? object.material : object.material ? [object.material] : [];
    for (const material of materials) {
      for (const value of Object.values(material)) {
        if (value && value.isTexture) value.dispose();
      }
      material.dispose();
    }
  });
  vrm = null;
}

async function load(url) {
  try {
    disposeModel();
    const loader = new GLTFLoader();
    loader.register(parser => new VRMLoaderPlugin(parser));
    const gltf = await loader.loadAsync(url);
    vrm = gltf.userData.vrm;
    if (!vrm) throw new Error('文件不包含 VRM 扩展');
    const leftArm = vrm.humanoid?.getNormalizedBoneNode?.('leftUpperArm');
    const rightArm = vrm.humanoid?.getNormalizedBoneNode?.('rightUpperArm');
    if (leftArm) leftArm.rotation.z = -1.08;
    if (rightArm) rightArm.rotation.z = 1.08;
    try { vrm.update(0); } catch (_) { }
    vrm.scene.updateMatrixWorld(true);
    const initial = new THREE.Box3().setFromObject(vrm.scene);
    const size = initial.getSize(new THREE.Vector3());
    const scale = 1.12 / Math.max(0.01, size.y);
    vrm.scene.scale.multiplyScalar(scale);
    vrm.scene.updateMatrixWorld(true);
    const fitted = new THREE.Box3().setFromObject(vrm.scene);
    const center = fitted.getCenter(new THREE.Vector3());
    vrm.scene.position.x -= center.x;
    vrm.scene.position.z -= center.z;
    vrm.scene.position.y -= fitted.min.y;
    modelBaseY = vrm.scene.position.y;
    modelBaseXRotation = vrm.scene.rotation.x;
    modelBaseYRotation = vrm.scene.rotation.y;
    scene.add(vrm.scene);
    window.chrome?.webview?.postMessage({ type: 'loaded', ok: true });
  } catch (error) {
    window.chrome?.webview?.postMessage({ type: 'loaded', ok: false, error: String(error?.message || error) });
  }
}

function setWeight(manager, name, value) {
  try { manager?.setValue(name, Math.max(0, Math.min(1, value))); } catch (_) { }
}

function animateEffects(time) {
  if (!state.effect) { effectPoints.visible = false; return; }
  effectPoints.visible = true;
  effectMaterial.color.setHex(effectColors[state.effect] || 0xf0d493);
  const positions = effectGeometry.attributes.position.array;
  for (let i = 0; i < effectCount; i++) {
    const n = i / effectCount;
    const angle = time * (state.effect === 'robot' ? 0.3 : 0.8) + n * Math.PI * 8;
    if (state.effect === 'fish') {
      positions[i * 3] = -0.56 + (i % 7) * 0.16 + Math.sin(time + i) * 0.03;
      positions[i * 3 + 1] = ((n + time * 0.16) % 1) * 1.45 + 0.08;
      positions[i * 3 + 2] = Math.sin(angle) * 0.18;
    } else if (state.effect === 'flame') {
      positions[i * 3] = Math.sin(i * 2.1) * 0.52 + Math.sin(time * 2 + i) * 0.08;
      positions[i * 3 + 1] = ((n + time * 0.3) % 1) * 1.55 + 0.05;
      positions[i * 3 + 2] = Math.cos(i * 1.7) * 0.24;
    } else if (state.effect === 'robot') {
      positions[i * 3] = Math.sin(time * 0.8) * 0.58;
      positions[i * 3 + 1] = 0.15 + n * 1.35;
      positions[i * 3 + 2] = Math.cos(time * 0.8 + n * 2) * 0.2;
    } else {
      positions[i * 3] = Math.cos(angle) * (0.55 + (i % 3) * 0.08);
      positions[i * 3 + 1] = 0.75 + Math.sin(angle * 0.73) * 0.56;
      positions[i * 3 + 2] = Math.sin(angle) * 0.28;
    }
  }
  effectGeometry.attributes.position.needsUpdate = true;
}

function animate() {
  requestAnimationFrame(animate);
  const now = performance.now() / 1000;
  const delta = Math.min(0.05, now - lastTime);
  lastTime = now;
  clock += delta;
  if (vrm) {
      try {
        const leftArm = vrm.humanoid?.getNormalizedBoneNode?.('leftUpperArm');
        const rightArm = vrm.humanoid?.getNormalizedBoneNode?.('rightUpperArm');
        if (leftArm) leftArm.rotation.z = -1.08 - Math.sin(clock * 1.4) * 0.04;
        if (rightArm) rightArm.rotation.z = 1.08 + Math.sin(clock * 1.4) * 0.04;
      } catch (_) { }
    const manager = vrm.expressionManager;
    for (const name of ['happy', 'relaxed', 'sad', 'angry', 'surprised', 'blink', 'aa', 'ih', 'ou']) {
      setWeight(manager, name, 0);
    }
    if (state.emotion === 'happy') setWeight(manager, 'happy', 0.82);
    else if (state.emotion === 'caring') setWeight(manager, 'relaxed', 0.65);
    else if (state.emotion === 'curious') setWeight(manager, 'surprised', 0.32);
    else if (state.emotion === 'worried') { setWeight(manager, 'sad', 0.45); setWeight(manager, 'relaxed', 0.2); }
    else if (state.emotion === 'serious' || state.emotion === 'focused') setWeight(manager, 'relaxed', 0.18);
    if (state.motion === 'rest' || state.motion === 'settle') setWeight(manager, 'relaxed', 0.55);
    if (Math.floor(clock * 10) % 43 === 0) setWeight(manager, 'blink', 1);
    if (state.speaking) {
      const syllable = 0.18 + Math.abs(Math.sin(clock * 11)) * 0.38;
      setWeight(manager, Math.floor(clock * 5) % 2 ? 'aa' : 'ou', syllable);
    }
    const rapid = state.motion === 'play' ? 1.8 : state.motion === 'observe' ? 1.25 : 1;
    const bounce = state.motion === 'play' ? Math.abs(Math.sin(clock * 3.1)) * 0.045 : Math.sin(clock * 1.5) * 0.015;
    vrm.scene.position.y = modelBaseY + bounce * rapid;
    vrm.scene.rotation.y = modelBaseYRotation + (state.motion === 'observe' ? Math.sin(clock * 0.9) * 0.16 : Math.sin(clock * 0.55) * 0.025);
    vrm.scene.rotation.x = modelBaseXRotation + (state.motion === 'play' ? Math.sin(clock * 2.6) * 0.035 : 0);
    try {
      const head = vrm.humanoid?.getNormalizedBoneNode?.('head');
      if (head) {
        head.rotation.x = state.motion === 'observe' ? Math.sin(clock * 1.2) * 0.12 : Math.sin(clock * 0.7) * 0.035;
        head.rotation.y = state.motion === 'observe' ? Math.sin(clock * 0.8) * 0.18 : Math.sin(clock * 0.6) * 0.05;
        head.rotation.z = state.emotion === 'happy' ? Math.sin(clock * 1.8) * 0.07 : 0;
      }
    } catch (_) { }
    vrm.update(delta);
  }
  animateEffects(clock);
  renderer.render(scene, camera);
}

window.youlingVrm = {
  load,
  setState(next) {
    if (!next || typeof next !== 'object') return;
    state.emotion = next.emotion || 'neutral';
    state.motion = next.motion || 'breathe';
    state.speaking = !!next.speaking;
    state.effect = next.effect || '';
  },
  showNote(text) {
    note.textContent = text || '';
    note.style.display = text ? 'block' : 'none';
  },
  capture() { return canvas.toDataURL('image/png'); }
};

let dragging = false;
let lastX = 0;
let lastY = 0;
canvas.addEventListener('mousedown', event => {
  if (event.button !== 0) return;
  dragging = true;
  lastX = event.screenX;
  lastY = event.screenY;
  event.preventDefault();
});
window.addEventListener('mousemove', event => {
  if (!dragging) return;
  const dx = event.screenX - lastX;
  const dy = event.screenY - lastY;
  lastX = event.screenX;
  lastY = event.screenY;
  if (dx || dy) window.chrome?.webview?.postMessage({ type: 'drag', dx, dy });
});
window.addEventListener('mouseup', () => dragging = false);
canvas.addEventListener('dblclick', () => window.chrome?.webview?.postMessage({ type: 'pat' }));
canvas.addEventListener('contextmenu', event => {
  event.preventDefault();
  window.chrome?.webview?.postMessage({ type: 'menu', x: event.clientX, y: event.clientY });
});

animate();
window.chrome?.webview?.postMessage({ type: 'ready' });
